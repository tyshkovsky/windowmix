using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32.SafeHandles;

namespace WindowMix;

public sealed partial class BrowserDeck
{
    private const string LocalAudioHost = ".deck-audio.windowmix.invalid";
    private const string PlayerPath = "/index.html";
    private const string AudioPath = "/track";
    private const string LocalAudioFormats = "WAV, MP3, FLAC, M4A, AAC, OGG or Opus";
    private const string LocalResponseHeaders = "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n";
    private LocalDeckAudio? localAudio;

    internal string LocalAudioStatus => pageStatus.Text;

    private void EnableLocalAudioDrop()
    {
        // Let WPF open Explorer files on a deck. Do not hand selected paths to the website.
        Browser.AllowExternalDrop = false;
        AllowDrop = true;
        AddHandler(DragDrop.PreviewDragEnterEvent, new DragEventHandler(OnLocalAudioDrag), true);
        AddHandler(DragDrop.PreviewDragOverEvent, new DragEventHandler(OnLocalAudioDrag), true);
        AddHandler(DragDrop.PreviewDropEvent, new DragEventHandler(OnLocalAudioDrop), true);
    }

    private void OnLocalAudioDrag(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var supported = LocalAudioDropPath(e.Data) is { } path && LocalAudioMime(path) is not null;
        e.Effects = Ready && supported ? e.AllowedEffects & DragDropEffects.Copy : DragDropEffects.None;
        if (!supported) pageStatus.Text = $"Drop one {LocalAudioFormats} file on this deck.";
        e.Handled = true;
    }

    private void OnLocalAudioDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = TryOpenLocalAudioDrop(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private static string? LocalAudioDropPath(IDataObject data) =>
        data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files ? files[0] : null;

    internal bool TryOpenLocalAudioDrop(IDataObject data)
    {
        if (LocalAudioDropPath(data) is { } path) return TryOpenLocalAudio(path);
        pageStatus.Text = $"Drop one {LocalAudioFormats} file on this deck.";
        return false;
    }

    internal bool TryOpenLocalAudio(string path)
    {
        if (!Ready)
        {
            pageStatus.Text = "Wait for this deck to finish starting before dropping a file.";
            return false;
        }
        if (LocalAudioMime(path) is not { } mime)
        {
            pageStatus.Text = $"Unsupported file. Drop one {LocalAudioFormats} file.";
            return false;
        }

        LocalDeckAudio incoming;
        try { incoming = LocalDeckAudio.Open(path, mime); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            pageStatus.Text = "Could not read the audio file. Check that the file is available and try again.";
            return false;
        }

        var previous = localAudio;
        localAudio = incoming;
        try
        {
            Browser.CoreWebView2.Navigate($"https://{incoming.Host}{PlayerPath}");
            previous?.Dispose();
            return true;
        }
        catch (InvalidOperationException)
        {
            localAudio = previous;
            incoming.Dispose();
            pageStatus.Text = "The audio deck closed while opening the file.";
            return false;
        }
    }

    private static string? LocalAudioMime(string path) => Path.GetExtension(path)?.ToLowerInvariant() switch
    {
        ".wav" or ".wave" => "audio/wav",
        ".mp3" => "audio/mpeg",
        ".flac" => "audio/flac",
        ".m4a" => "audio/mp4",
        ".aac" => "audio/aac",
        ".ogg" or ".oga" or ".opus" => "audio/ogg",
        _ => null
    };

    private bool IsLocalAudioPage(Uri? uri) => localAudio is { } track && IsLocalAudioOrigin(uri, track) &&
        uri!.AbsolutePath == PlayerPath;

    private static bool IsLocalAudioAddress(Uri? uri) => uri is { IsAbsoluteUri: true, Scheme: "https" } &&
        uri.Host.EndsWith(LocalAudioHost, StringComparison.OrdinalIgnoreCase);

    private void ReleaseLocalAudio()
    {
        StopJog();
        localAudio?.Dispose();
        localAudio = null;
    }

    private static bool IsLocalAudioOrigin(Uri? uri, LocalDeckAudio track) =>
        uri is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0, Query.Length: 0 } &&
        uri.Host.Equals(track.Host, StringComparison.OrdinalIgnoreCase);

    private bool UpdateLocalAudioStatus()
    {
        if (!IsLocalAudioPage(Browser.Source)) return false;
        pageStatus.Text = Browser.CoreWebView2.DocumentTitle switch
        {
            "WindowMix local audio ready" => "Local audio ready · press play",
            "WindowMix local audio error" => "Could not decode this audio. Try a standard WAV, MP3 or FLAC file.",
            _ => "Loading local audio…"
        };
        return true;
    }

    private void ConfigureLocalAudioResources()
    {
        var core = Browser.CoreWebView2;
        core.AddWebResourceRequestedFilter($"https://*{LocalAudioHost}/*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += OnLocalAudioRequest;
        core.DocumentTitleChanged += (_, _) => UpdateLocalAudioStatus();
    }

    private void OnLocalAudioRequest(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (Environment is not { } environment) return;
        var request = e.Request;
        if (localAudio is not { } track || !Uri.TryCreate(request.Uri, UriKind.Absolute, out var uri) ||
            !IsLocalAudioOrigin(uri, track) || request.Method is not ("GET" or "HEAD"))
        {
            e.Response = environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", LocalResponseHeaders);
            return;
        }

        if (uri.AbsolutePath == PlayerPath && e.ResourceContext == CoreWebView2WebResourceContext.Document &&
            (!request.Headers.Contains("Sec-Fetch-Dest") || request.Headers.GetHeader("Sec-Fetch-Dest") == "document"))
        {
            var html = request.Method == "HEAD" ? Stream.Null : new MemoryStream(track.Player, writable: false);
            e.Response = environment.CreateWebResourceResponse(html, 200, "OK", LocalResponseHeaders +
                $"Content-Length: {track.Player.Length.ToString(CultureInfo.InvariantCulture)}\r\n" +
                "Content-Type: text/html; charset=utf-8\r\n" +
                "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; media-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'\r\n");
            return;
        }

        if (uri.AbsolutePath != AudioPath || e.ResourceContext != CoreWebView2WebResourceContext.Media ||
            !IsLocalAudioPage(Browser.Source) || request.Headers.Contains("Sec-Fetch-Site") &&
            request.Headers.GetHeader("Sec-Fetch-Site") is not ("same-origin" or "none"))
        {
            e.Response = environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", LocalResponseHeaders);
            return;
        }

        var length = track.Length;
        var header = request.Headers.Contains("Range") ? request.Headers.GetHeader("Range") : null;
        if (!TryResolveLocalAudioRange(header, length, out var start, out var end))
        {
            e.Response = environment.CreateWebResourceResponse(Stream.Null, 416, "Range Not Satisfiable",
                LocalResponseHeaders + FormattableString.Invariant($"Content-Range: bytes */{length}\r\n"));
            return;
        }

        var count = end - start + 1;
        var response = request.Method == "HEAD" ? Stream.Null : track.OpenSlice(start, count);
        var partial = header is not null;
        var headers = LocalResponseHeaders +
            FormattableString.Invariant($"Content-Type: {track.Mime}\r\nAccept-Ranges: bytes\r\nContent-Length: {count}\r\n");
        if (partial) headers += FormattableString.Invariant($"Content-Range: bytes {start}-{end}/{length}\r\n");
        e.Response = environment.CreateWebResourceResponse(response, partial ? 206 : 200,
            partial ? "Partial Content" : "OK", headers);
    }

    internal static bool TryResolveLocalAudioRange(string? header, long length, out long start, out long end)
    {
        start = 0;
        end = length - 1;
        if (length <= 0) return false;
        if (header is null) return true;
        if (!header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return false;
        var value = header.AsSpan(6).Trim();
        var separator = value.IndexOf('-');
        if (separator < 0) return false;
        var first = value[..separator];
        var last = value[(separator + 1)..];
        if (first.IsEmpty)
        {
            if (!ReadNumber(last, out var suffix) || suffix <= 0) return false;
            start = Math.Max(0, length - suffix);
            return true;
        }
        if (!ReadNumber(first, out start) || start >= length) return false;
        if (last.IsEmpty) return true;
        if (!ReadNumber(last, out var stop) || stop < start) return false;
        end = Math.Min(end, stop);
        return true;

        static bool ReadNumber(ReadOnlySpan<char> value, out long result) =>
            long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
    }

    private sealed class LocalDeckAudio(SafeFileHandle file, long length, string mime, string name) : IDisposable
    {
        internal string Host { get; } = Guid.NewGuid().ToString("N") + LocalAudioHost;
        internal string Mime { get; } = mime;
        internal long Length { get; } = length;
        internal byte[] Player { get; } = RenderPlayer(name);

        internal static LocalDeckAudio Open(string path, string mime)
        {
            var fullPath = Path.GetFullPath(path);
            if (!Path.IsPathFullyQualified(path) || Path.GetPathRoot(fullPath) is not { Length: 3 } ||
                (File.GetAttributes(fullPath) & (FileAttributes.Directory | FileAttributes.Device)) != 0)
                throw new IOException("Choose a local audio file.");
            var file = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                FileOptions.RandomAccess);
            try
            {
                var length = RandomAccess.GetLength(file);
                if (length <= 0) throw new IOException("The audio file is empty.");
                return new LocalDeckAudio(file, length, mime, Path.GetFileName(fullPath));
            }
            catch { file.Dispose(); throw; }
        }

        internal Stream OpenSlice(long start, long count) => new LocalAudioSlice(file, start, count);
        public void Dispose() => file.Dispose();

        private static byte[] RenderPlayer(string name) => Encoding.UTF8.GetBytes($$"""
            <!doctype html><html lang="en"><meta charset="utf-8"><title>WindowMix local audio</title>
            <style>
            body{margin:0;padding:24px;background:#101622;color:#e5eaf3;font:16px 'Segoe UI',sans-serif}
            article{max-width:750px;margin:auto} h1{font-size:clamp(20px,5vw,36px);overflow-wrap:anywhere;margin:12px 0}
            small,p{color:#97a9c5} audio{display:block;width:100%;margin-top:16px}
            @media (max-height:300px) {
                body{padding:8px} small{display:none}
                h1{margin:0;font-size:16px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
                audio,p{margin:6px 0}
            }
            </style>
            <article><small>LOCAL AUDIO</small><h1>{{WebUtility.HtmlEncode(name)}}</h1>
            <audio controls controlslist="nodownload noplaybackrate" preload="metadata"></audio>
            <p id="local-status" role="status">Loading audio…</p></article>
            <script>
            {{DeckEqScript}}
            const audio=document.querySelector('audio'), statusLine=document.querySelector('#local-status');
            audio.addEventListener('loadedmetadata',()=>{
                document.title='WindowMix local audio ready';statusLine.textContent='Ready · press play';
                if('mediaSession' in navigator)navigator.mediaSession.metadata=new MediaMetadata({title:document.querySelector('h1').textContent});
            });
            audio.addEventListener('play',()=>{
                statusLine.textContent='Playing';
                void window.WindowMixDeckEq.connectMedia(audio);
            });
            audio.addEventListener('pause',()=>statusLine.textContent='Paused');
            audio.addEventListener('ended',()=>statusLine.textContent='Finished');
            audio.addEventListener('error',()=>{
                document.title='WindowMix local audio error';
                statusLine.textContent='Could not decode this audio. Try a standard WAV, MP3 or FLAC file.';
            });
            let audition, fragment;
            function scratchFragment(context, encoded, volume) {
                const pcm = atob(encoded);
                const buffer = context.createBuffer(1, pcm.length / 2, 48000);
                const data = buffer.getChannelData(0);
                for (let i=0;i<data.length;i++) {
                    const sample = pcm.charCodeAt(2*i) | pcm.charCodeAt(2*i+1)<<8;
                    data[i] = (sample<<16>>16) / 32768 * volume;
                }
                const source = context.createBufferSource();
                source.buffer = buffer;
                source.connect(window.WindowMixDeckEq.input(context));
                source.start();
                return source;
            }
            window.localTransport = command => {
                if (!Number.isFinite(audio.duration)) return null;
                if (command) {
                    if (fragment) { fragment.stop(); fragment = null; }
                    if (!command.play) audio.pause();
                    audio.currentTime = command.time;
                    if (command.play && audio.paused && command.time < audio.duration)
                        audio.play().catch(()=>statusLine.textContent='Press play to resume');
                    if (command.grain && !audio.muted && audio.volume > 0) {
                        audition ??= window.WindowMixDeckEq.playbackContext();
                        if (audition.state === 'suspended') void audition.resume();
                        if (audition.state === 'running')
                            fragment = scratchFragment(audition, command.grain, audio.volume);
                    }
                }
                return [audio.currentTime, audio.duration, audio.paused ? 0 : 1];
            };
            audio.src='/track';
            </script></html>
            """);
    }

    private sealed class LocalAudioSlice(SafeFileHandle file, long offset, long count) : Stream
    {
        private long position;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => count;
        public override long Position { get => position; set => Seek(value, SeekOrigin.Begin); }
        public override int Read(byte[] buffer, int offsetInBuffer, int size) => Read(buffer.AsSpan(offsetInBuffer, size));
        public override int Read(Span<byte> buffer)
        {
            var size = (int)Math.Min(buffer.Length, Math.Max(0, count - position));
            if (size == 0) return 0;
            var read = RandomAccess.Read(file, buffer[..size], offset + position);
            position += read;
            return read;
        }
        public override long Seek(long change, SeekOrigin origin)
        {
            var value = checked(change + (origin switch
            {
                SeekOrigin.Begin => 0,
                SeekOrigin.Current => position,
                SeekOrigin.End => count,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            }));
            if (value < 0) throw new IOException("Cannot seek before the audio slice.");
            return position = value;
        }
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offsetInBuffer, int size) => throw new NotSupportedException();
    }
}
