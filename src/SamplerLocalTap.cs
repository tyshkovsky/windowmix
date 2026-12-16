using System.Runtime.InteropServices;
using System.Text.Json;

namespace WindowMix;

// The only input is the app-owned local player's /track element. Keep WebView
// messaging disabled. Never subscribe to the browser or audio session process.
internal sealed class SamplerLocalTap
{
    private readonly BrowserDeck deck;
    private readonly long generation;
    private readonly string address;
    private readonly string token = Guid.NewGuid().ToString("N");
    private readonly bool right;
    private readonly Func<float> gain;
    private long? offset;
    private bool stopped;

    internal SamplerLocalTap(BrowserDeck deck, bool right, Func<float> gain)
    {
        this.deck = deck;
        this.right = right;
        this.gain = gain;
        generation = deck.NavigationGeneration;
        address = deck.Ready ? deck.Browser.Source?.AbsoluteUri ?? "" : "";
        if (!Valid) throw new InvalidOperationException($"Load a local file on Deck {(right ? "B" : "A")} first.");
    }

    internal static bool LocalAddress(Uri? uri)
    {
        const string suffix = ".deck-audio.windowmix.invalid";
        return uri is { Scheme: "https", IsDefaultPort: true, AbsolutePath: "/index.html",
            Query.Length: 0, Fragment.Length: 0, UserInfo.Length: 0 } &&
            uri.Host.Length == 32 + suffix.Length && uri.Host.EndsWith(suffix, StringComparison.Ordinal) &&
            Guid.TryParseExact(uri.Host[..32], "N", out _);
    }

    internal bool Waiting { get; private set; }

    internal bool Valid => !stopped && deck.Ready && deck.NavigationGeneration == generation &&
        deck.LocalTransport.Position.Duration > 0 && LocalAddress(deck.Browser.Source) && deck.IsLocalAudioPage(deck.Browser.Source) &&
        deck.Browser.Source.AbsoluteUri == address;

    private string Guard => $"location.href === {JsonSerializer.Serialize(address)}";

    internal async Task Start()
    {
        if (!Valid) throw new InvalidOperationException("Local source changed.");
        var result = await deck.Browser.ExecuteScriptAsync($$"""
            (() => {
                if (!({{Guard}})) return false;
                const media = document.querySelector('audio');
                const valid = () => media && media.currentSrc === location.origin + '/track' &&
                    !media.srcObject && !media.mediaKeys && Number.isFinite(media.duration);
                if (!valid()) return false;
                window.wmRecent?.stop();
                const queue = [];
                let context, stream, node, source, timer;
                function resume() { void context.resume().catch(stop); }
                function stop() {
                    media.removeEventListener('play', resume);
                    if (stream) stream.onaddtrack = null;
                    clearTimeout(timer);
                    window.removeEventListener('pagehide', stop);
                    if (window.wmRecent?.token === '{{token}}') delete window.wmRecent;
                    queue.length = 0;
                    if (node) { node.onaudioprocess = null; node.disconnect(); }
                    source?.disconnect();
                    stream?.getTracks().forEach(track => track.stop());
                    if (context && context.state !== 'closed') void context.close();
                }
                function read() {
                    if (!valid()) { stop(); return null; }
                    clearTimeout(timer);
                    timer = setTimeout(stop, 2500);
                    return [context.state, queue.splice(0)];
                }
                try {
                    context = new AudioContext({ sampleRate: 44100, sinkId: {type: 'none'} });
                    stream = media.captureStream();
                    // The local page CSP forbids external and blob worklet modules.
                    // A silent side branch leaves the normal player route untouched.
                    node = context.createScriptProcessor(2048, 2, 1);
                    node.connect(context.destination);
                    function attach() {
                        source?.disconnect();
                        const track = stream.getAudioTracks().find(t => t.readyState === 'live');
                        if (!track) return;
                        source = context.createMediaStreamSource(new MediaStream([track]));
                        source.connect(node);
                    }
                    stream.onaddtrack = attach;
                    attach();
                    node.onaudioprocess = event => {
                        if (!valid()) { stop(); return; }
                        const buffer = event.inputBuffer;
                        const pcm = new Int16Array(buffer.length * 2);
                        for (let c = 0; c < 2; c++) {
                            const channel = buffer.getChannelData(c);
                            for (let i = 0; i < channel.length; i++)
                                pcm[2*i+c] = Math.max(-32768, Math.min(32767, Math.round(channel[i]*32768)));
                        }
                        if (queue.length >= 24) queue.shift();
                        queue.push([Math.round(event.playbackTime * 44100),
                            btoa(String.fromCharCode(...new Uint8Array(pcm.buffer)))]);
                    };
                    window.addEventListener('pagehide', stop);
                    window.wmRecent = {token:'{{token}}', read, stop};
                    read();
                    media.addEventListener('play', resume);
                    resume();
                    return true;
                } catch { stop(); return false; }
            })()
            """);
        if (result != "true" || !Valid) throw new InvalidOperationException("Local capture unavailable. Play the file and arm again.");
    }

    internal async Task Drain(SamplerRollingCapture ring)
    {
        if (!Valid) throw new InvalidOperationException("Local source changed.");
        var level = gain();
        var response = await deck.Browser.ExecuteScriptAsync(
            $"{Guard} && window.wmRecent?.token === '{token}' ? window.wmRecent.read() : null");
        if (!Valid || response == "null") throw new InvalidOperationException("Local capture interrupted.");
        using var data = JsonDocument.Parse(response);
        Waiting = data.RootElement[0].GetString() != "running";
        var packets = data.RootElement[1];
        if (packets.GetArrayLength() == 0) return;
        // Anchor each context to the shared capture clock. Media time may jump
        // or repeat. Only the monotonic audio render time indexes the ring.
        var last = packets[packets.GetArrayLength() - 1][0].GetInt64();
        var anchor = ring.ElapsedFrames - 2048 - last;
        if (offset == null || Math.Abs(offset.Value - anchor) > 4410) offset = anchor;
        foreach (var packet in packets.EnumerateArray())
        {
            var frame = packet[0].GetInt64() + offset.Value;
            if (frame < 0) continue;
            var bytes = packet[1].GetBytesFromBase64();
            if (bytes.Length != 8192) throw new InvalidOperationException("Incomplete local audio.");
            ring.Push(right, MemoryMarshal.Cast<byte, short>(bytes), frame, level);
        }
    }

    internal async void Stop()
    {
        if (stopped) return;
        stopped = true;
        try
        {
            if (deck.Ready && deck.NavigationGeneration == generation)
                await deck.Browser.ExecuteScriptAsync($"{Guard} && window.wmRecent?.token === '{token}' && window.wmRecent.stop()");
        }
        catch (Exception) { /* Navigation destroys the tap. A stalled page also expires its own lease. */ }
    }
}
