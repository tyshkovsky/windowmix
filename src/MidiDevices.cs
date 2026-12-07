using System.Collections.Concurrent;
using NAudio.Midi;

namespace WindowMix;

public sealed record MidiPort(int Index, string Key, string Name);

/// <summary>
/// Standard Windows MIDI 1.0 inputs. Lifecycle calls belong on the UI thread;
/// events arrive on a driver callback thread and must be dispatched by the UI.
/// </summary>
public sealed class MidiDevices : IDisposable
{
    private sealed class Connection(MidiPort port, MidiIn input)
    {
        public readonly long Token = Interlocked.Increment(ref nextToken);
        public readonly MidiPort Port = port;
        public readonly MidiIn Input = input;
        public volatile bool Active;
        public EventHandler<MidiInMessageEventArgs>? DataHandler;
        public EventHandler<MidiInMessageEventArgs>? ErrorHandler;
    }

    private readonly ConcurrentDictionary<string, Connection> connections = new(StringComparer.Ordinal);
    private static long nextToken;
    private bool disposed;

    public event Action<string, int, long>? MessageReceived;
    public event Action<string>? Error;
    public IReadOnlyCollection<string> ConnectedKeys => connections.Keys.ToArray();
    public bool IsConnectionCurrent(string key, long token) => connections.TryGetValue(key, out var connection) && connection.Active && connection.Token == token;

    public static IReadOnlyList<MidiPort> Enumerate()
    {
        var result = new List<MidiPort>();
        var duplicates = new Dictionary<string, int>(StringComparer.Ordinal);
        var count = MidiIn.NumberOfDevices;
        for (var index = 0; index < count; index++)
        {
            var info = MidiIn.DeviceInfo(index);
            // Device indices change on USB reconnect. WinMM exposes no serial ID.
            // The occurrence suffix distinguishes otherwise identical port names.
            var identity = $"{(int)info.Manufacturer}:{info.ProductId}:{Uri.EscapeDataString(info.ProductName)}";
            duplicates.TryGetValue(identity, out var occurrence);
            duplicates[identity] = occurrence + 1;
            result.Add(new MidiPort(index, $"{identity}:{occurrence}",
                occurrence == 0 ? info.ProductName : $"{info.ProductName} ({occurrence + 1})"));
        }
        return result;
    }

    public void Connect(MidiPort port)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (connections.ContainsKey(port.Key)) return;
        // Resolve again just before opening so a stale list cannot open another port.
        var current = Enumerate().FirstOrDefault(p => p.Key == port.Key)
            ?? throw new InvalidOperationException($"{port.Name} is no longer available. Refresh MIDI devices.");
        Connection? connection = null;
        try
        {
            connection = new Connection(current, new MidiIn(current.Index));
            var captured = connection;
            connection.DataHandler = (_, args) =>
            {
                if (!IsCurrent(captured)) return;
                try { MessageReceived?.Invoke(captured.Port.Key, args.RawMessage, captured.Token); }
                catch (Exception ex) { Report($"MIDI message handler: {ex.Message}"); }
            };
            connection.ErrorHandler = (_, _) =>
            {
                if (IsCurrent(captured)) Report($"Invalid MIDI data from {captured.Port.Name}. Check the controller's MIDI mode.");
            };
            connection.Input.MessageReceived += connection.DataHandler;
            connection.Input.ErrorReceived += connection.ErrorHandler;
            connections[current.Key] = connection;
            connection.Active = true;
            connection.Input.Start();
        }
        catch (Exception ex)
        {
            if (connection != null)
            {
                connections.TryRemove(current.Key, out _);
                Close(connection);
            }
            throw new InvalidOperationException($"Could not open {current.Name}: {ex.Message}. Close other apps using this MIDI port, check its driver, then reconnect.", ex);
        }
    }

    private bool IsCurrent(Connection connection) => connection.Active &&
        connections.TryGetValue(connection.Port.Key, out var current) && ReferenceEquals(current, connection);

    public void Disconnect(string key)
    {
        if (connections.TryRemove(key, out var connection)) Close(connection);
    }

    public void DisconnectAll()
    {
        foreach (var key in connections.Keys) Disconnect(key);
    }

    private void Close(Connection connection)
    {
        connection.Active = false;
        connection.Input.MessageReceived -= connection.DataHandler;
        connection.Input.ErrorReceived -= connection.ErrorHandler;
        try { connection.Input.Stop(); }
        catch (Exception ex) { Report($"Stopping {connection.Port.Name}: {ex.Message}"); }
        finally
        {
            try { connection.Input.Dispose(); }
            catch (Exception ex) { Report($"Closing {connection.Port.Name}: {ex.Message}"); }
        }
    }

    private void Report(string message)
    {
        // Never allow application exceptions to unwind through a native MIDI callback.
        try { Error?.Invoke(message); } catch { }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        DisconnectAll();
    }
}
