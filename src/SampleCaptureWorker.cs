using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WindowMix;

internal static class SampleCaptureWorker
{
    private const string WorkerArgument = "--sample-capture-worker";
    private const string ContinuousArgument = "--continuous";
    private const string PipePrefix = "WindowMix-Sample-";
    private const byte Ready = 1, Packet = 2, Failed = 3;
    private const int MaximumPacketFrames = ProcessLoopback.SampleRate;

    internal static void Read(uint processId, WaitHandle stop, Action started, ProcessLoopback.PacketHandler handlePacket) =>
        Read(processId, stop, started, handlePacket, continuous: false);

    internal static void Read(uint processId, WaitHandle stop, Action started, ProcessLoopback.PacketHandler handlePacket,
        bool continuous)
    {
        // A fresh worker releases Windows' process-loopback state even on builds
        // that refuse to open the same target again within one capturing process.
        var pipeName = PipePrefix + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var deadline = startup.Token.Register(pipe.Dispose);
        var stopRegistration = ThreadPool.RegisterWaitForSingleObject(stop, (_, _) => pipe.Dispose(), null, -1, true);
        try
        {
            if (stop.WaitOne(0)) return;
            using var worker = Launch(pipeName, processId, continuous);
            try
            {
                pipe.WaitForConnectionAsync(startup.Token).GetAwaiter().GetResult();
                if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var peer) || peer != (uint)worker.Id)
                    throw new InvalidDataException("WindowMix could not verify the sample recording helper.");
                using var reader = new BinaryReader(pipe);
                var first = reader.ReadByte();
                if (first == Failed) ThrowWorkerError(reader);
                if (first != Ready) throw new InvalidDataException("The sample recording helper did not start.");
                startup.CancelAfter(Timeout.InfiniteTimeSpan);
                started();
                ReadPackets(reader, stop, handlePacket);
            }
            finally
            {
                pipe.Dispose();
                if (!worker.WaitForExit(2000))
                {
                    try { worker.Kill(); }
                    catch (InvalidOperationException) when (worker.HasExited) { }
                    worker.WaitForExit(1000);
                }
            }
        }
        catch (Exception ex) when (stop.WaitOne(0) && ex is IOException or ObjectDisposedException or OperationCanceledException) { }
        catch (Exception ex) when (startup.IsCancellationRequested)
        {
            throw new TimeoutException("Windows did not start the sample recording helper.", ex);
        }
        finally { stopRegistration.Unregister(null); }
    }

    private static Process Launch(string pipeName, uint processId, bool continuous)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("WindowMix could not locate its executable.");
        var launch = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
            launch.ArgumentList.Add(typeof(SampleCaptureWorker).Assembly.Location);
        launch.ArgumentList.Add(WorkerArgument);
        launch.ArgumentList.Add(pipeName);
        launch.ArgumentList.Add(processId.ToString(CultureInfo.InvariantCulture));
        if (continuous) launch.ArgumentList.Add(ContinuousArgument);
        return Process.Start(launch) ?? throw new InvalidOperationException("WindowMix could not start the sample recording helper.");
    }

    private static void ReadPackets(BinaryReader reader, WaitHandle stop, ProcessLoopback.PacketHandler handlePacket)
    {
        var buffer = new short[8192];
        while (!stop.WaitOne(0))
        {
            var message = reader.ReadByte();
            if (message == Failed) ThrowWorkerError(reader);
            if (message != Packet) throw new InvalidDataException("The sample recording helper returned an invalid packet.");
            var frames = reader.ReadInt32();
            var time = reader.ReadDouble();
            var flags = reader.ReadByte();
            if (frames is <= 0 or > MaximumPacketFrames || !double.IsFinite(time) || flags > 3)
                throw new InvalidDataException("The sample recording helper returned invalid audio.");

            var samples = ReadOnlySpan<short>.Empty;
            if ((flags & 2) == 0)
            {
                var length = frames * ProcessLoopback.Channels;
                if (length > buffer.Length) buffer = new short[length];
                var audio = buffer.AsSpan(0, length);
                reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(audio));
                samples = audio;
            }
            handlePacket(samples, frames, time, (flags & 1) != 0);
        }
    }

    private static void ThrowWorkerError(BinaryReader reader) => Marshal.ThrowExceptionForHR(reader.ReadInt32(), new IntPtr(-1));

    internal static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length == 0 || !string.Equals(args[0], WorkerArgument, StringComparison.Ordinal)) return false;
        var continuous = args.Length == 4 && string.Equals(args[3], ContinuousArgument, StringComparison.Ordinal);
        if ((args.Length != 3 && !continuous) || !ValidPipeName(args[1]) ||
            !uint.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var processId) ||
            processId is <= 4 or > int.MaxValue)
        {
            exitCode = 2;
            return true;
        }

        using var pipe = new NamedPipeClientStream(".", args[1], PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            pipe.Connect(5000);
            // WPF calls this command on its STA thread. Process loopback uses MTA.
            Task.Run(() => RunCapture(pipe, processId, continuous)).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or TimeoutException or UnauthorizedAccessException)
        {
            exitCode = 3;
        }
        return true;
    }

    private static bool ValidPipeName(string name) =>
        name.Length == PipePrefix.Length + 32 && name.StartsWith(PipePrefix, StringComparison.Ordinal) &&
        Guid.TryParseExact(name.AsSpan(PipePrefix.Length), "N", out _);

    private static void RunCapture(NamedPipeClientStream pipe, uint processId, bool continuous)
    {
        using var stop = new ManualResetEvent(false);
        using var lifetime = new CancellationTokenSource(continuous ? Timeout.InfiniteTimeSpan :
            TimeSpan.FromSeconds(SampleCapture.MaximumSeconds + 20));
        using var deadline = lifetime.Token.Register(pipe.Dispose);
        var monitor = MonitorParentAsync();
        using var writer = new BinaryWriter(pipe);
        try
        {
            ProcessLoopback.Read(processId, stop, () => writer.Write(Ready), (samples, frames, time, discontinuity) =>
            {
                writer.Write(Packet);
                writer.Write(frames);
                writer.Write(time);
                writer.Write((byte)((discontinuity ? 1 : 0) | (samples.IsEmpty ? 2 : 0)));
                if (!samples.IsEmpty) writer.Write(MemoryMarshal.AsBytes(samples));
            });
        }
        catch (Exception ex) when (!stop.WaitOne(0))
        {
            writer.Write(Failed);
            writer.Write(ex.HResult);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        finally
        {
            pipe.Dispose();
            monitor.GetAwaiter().GetResult();
        }

        async Task MonitorParentAsync()
        {
            try { await pipe.ReadAsync(new byte[1]).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
            finally { stop.Set(); }
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);
}
