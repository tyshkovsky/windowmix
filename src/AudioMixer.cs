using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace WindowMix;

public sealed class AudioMixer : IDisposable
{
    private readonly object mailbox = new();
    private readonly AutoResetEvent workAvailable = new(false);
    private Thread? worker;
    private bool disposed;
    private Discovery? pendingDiscovery;
    private Targets targets = new(.8f, 0, false, false, true);
    private volatile AudioMixerSnapshot snapshot = AudioMixerSnapshot.Empty;

    private sealed record Discovery(IReadOnlySet<uint>[] Decks, string? Error);
    private readonly record struct Targets(float A, float B, bool MutedA, bool MutedB, bool Smooth);

    public IReadOnlyList<int> SessionCounts => snapshot.SessionCounts;
    public IReadOnlySet<uint>[] DeckProcessIds { get; private set; } = [new HashSet<uint>(), new HashSet<uint>()];
    public string? Error => snapshot.Error;
    public IReadOnlyList<string> Diagnostics => snapshot.Diagnostics;

    // WebView2 process IDs must be obtained on the owning dispatcher. The worker
    // sees only copied IDs and owns all Core Audio interfaces.
    public void Discover(CoreWebView2Environment? a, CoreWebView2Environment? b)
    {
        string? error = null;
        IReadOnlySet<uint> ProcessIds(CoreWebView2Environment? environment)
        {
            if (environment == null) return new HashSet<uint>();
            try { return environment.GetProcessInfos().Select(p => (uint)p.ProcessId).ToHashSet(); }
            catch (Exception ex)
            {
                error = "Could not read the deck's audio processes: " + ex.Message;
                return new HashSet<uint>();
            }
        }

        IReadOnlySet<uint>[] decks = [ProcessIds(a), ProcessIds(b)];
        lock (mailbox)
        {
            if (disposed) return;
            DeckProcessIds = decks;
            pendingDiscovery = new Discovery(decks, error);
            if (worker == null)
            {
                worker = new Thread(Run) { IsBackground = true, Name = "WindowMix audio mixer" };
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
            }
            workAvailable.Set();
        }
    }

    public void SetTargets(float a, float b, bool mutedA, bool mutedB) =>
        QueueTargets(new Targets(mutedA ? 0 : a, mutedB ? 0 : b, mutedA, mutedB, true));

    public void Apply(float a, float b) => QueueTargets(new Targets(a, b, false, false, false));

    // Return the most recent actual Windows session volumes without a COM call
    // from the test, UI, or other consumers.
    public float[] ReadVolumes(int deck) => snapshot.Volumes[deck].ToArray();

    private void QueueTargets(Targets next)
    {
        lock (mailbox)
        {
            if (disposed || next == targets) return;
            targets = next;
            if (worker != null) workAvailable.Set();
        }
    }

    private sealed record MeterSnapshot(StereoLevel? A,StereoLevel? B,long At);
    private volatile MeterSnapshot levels=new(null,null,0);
    private int meterRequest;

    internal (StereoLevel? A,StereoLevel? B) RequestLevels(bool a,bool b)
    {
        lock (mailbox)
        {
            if (disposed || worker==null || (!a && !b)) return default;
            meterRequest=(a?1:0)|(b?2:0);
            workAvailable.Set();
        }
        var sample=levels;
        return Environment.TickCount64-sample.At<250 ? (sample.A,sample.B) : default;
    }

    private void Run()
    {
        using var sessions = new AudioMixerSessions();
        float currentA = .8f, currentB = 0;
        long lastUpdate = Stopwatch.GetTimestamp();
        bool moving = false;
        Targets previousRequest = default;

        void UpdateGains(bool newSessions)
        {
            Targets request;
            lock (mailbox)
            {
                if (disposed) return;
                request = targets;
            }

            var now = Stopwatch.GetTimestamp();
            var elapsed = moving ? Stopwatch.GetElapsedTime(lastUpdate, now).TotalSeconds : .004;
            if (!newSessions && moving && request == previousRequest && elapsed < .006) return;
            lastUpdate = now;
            previousRequest = request;
            var nextA = request.MutedA || !request.Smooth ? request.A : Smooth(currentA, request.A, elapsed);
            var nextB = request.MutedB || !request.Smooth ? request.B : Smooth(currentB, request.B, elapsed);
            moving = nextA != request.A || nextB != request.B;
            if (!newSessions && nextA == currentA && nextB == currentB) return;
            currentA = nextA;
            currentB = nextB;
            snapshot = sessions.Apply(currentA, currentB);
        }

        try
        {
            while (true)
            {
                workAvailable.WaitOne(moving ? 8 : Timeout.Infinite);
                Discovery? discovery;
                int requested;
                lock (mailbox)
                {
                    if (disposed) break;
                    requested=meterRequest;
                    meterRequest=0;
                    discovery = pendingDiscovery;
                    pendingDiscovery = null;
                }

                UpdateGains(false);
                if (requested!=0)
                    levels=new((requested&1)!=0 ? sessions.ReadLevel(0) : null,
                        (requested&2)!=0 ? sessions.ReadLevel(1) : null,Environment.TickCount64);
                if (discovery == null) continue;

                // Service the fader between discovery calls. New sessions
                // receive the newest gain rather than an old queued position.
                sessions.Discover(discovery.Decks, discovery.Error, () => UpdateGains(false));
                UpdateGains(true);
            }
        }
        catch (Exception ex)
        {
            snapshot = AudioMixerSnapshot.Empty with { Error = "Audio mixer stopped: " + ex.Message };
        }
        finally
        {
            lock (mailbox)
            {
                disposed = true;
                workAvailable.Dispose();
            }
        }
    }

    private static float Smooth(float value, float target, double seconds)
    {
        const double timeConstant = .012;
        var next = value + (target - value) * (1 - Math.Exp(-seconds / timeConstant));
        return Math.Abs(next - target) < .0001 ? target : (float)next;
    }

    public void Dispose()
    {
        lock (mailbox)
        {
            if (disposed) return;
            disposed = true;
            pendingDiscovery = null;
            if (worker == null) workAvailable.Dispose();
            else workAvailable.Set();
        }
    }
}
