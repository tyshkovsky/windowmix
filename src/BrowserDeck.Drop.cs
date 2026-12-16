using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using NAudio.Wave;

namespace WindowMix;

public sealed partial class BrowserDeck
{
    private CancellationTokenSource? pendingDrop;
    private readonly TextBlock dropMessage = new();
    private readonly System.Windows.Threading.DispatcherTimer clearDropMessage = new() {
        Interval = TimeSpan.FromSeconds(7)
    };
    internal event Action<string>? DropFeedback;
    private string DropHelp => $"Deck {name} · Drop one {LocalAudioFormats} file or MP4 with audio. Loads paused.";

    internal TextBlock DropLabel()
    {
        var label = new TextBlock {
            FontSize = 11, Padding = new Thickness(5, 3, 5, 3), TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromRgb(16, 30, 39)),
            Foreground = Brushes.PaleTurquoise, ToolTip = DropHelp
        };
        label.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Text") { Source = dropMessage });
        label.SetBinding(ToolTipProperty, new System.Windows.Data.Binding("ToolTip") { Source = dropMessage });
        System.Windows.Automation.AutomationProperties.SetName(label, DropHelp);
        return label;
    }

    private void Feedback(string message = "")
    {
        clearDropMessage.Stop();
        dropMessage.Text = message.Length == 0 ? $"Drop on {name} · WAV, MP3, FLAC, MP4" : message;
        dropMessage.ToolTip = message.Length == 0 ? DropHelp : message + "\n" + DropHelp;
        DropFeedback?.Invoke(message);
    }

    private void EnableLocalAudioDrop()
    {
        clearDropMessage.Tick += (_, _) => Feedback();
        Browser.AllowExternalDrop = false;
        Browser.AllowDrop = true;
        AttachDropTarget(this);
        AttachDropTarget(address);
        Feedback();
        NavigationChanged += () => { pendingDrop?.Cancel(); Feedback(); };
    }

    internal void AttachDropTarget(UIElement target)
    {
        target.AllowDrop = true;
        // The outer Groove rack can contain several registered targets. Handle only once.
        target.PreviewDragEnter += OnLocalAudioDrag;
        target.PreviewDragOver += OnLocalAudioDrag;
        target.PreviewDragLeave += (_, e) =>
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && pendingDrop == null) Feedback();
        };
        target.PreviewDrop += OnLocalAudioDrag;
    }

    private void OnLocalAudioDrag(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        bool drop = e.RoutedEvent == DragDrop.PreviewDropEvent;
        if (drop) pendingDrop?.Cancel();
        string? path = null;
        try
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files) path = files[0];
        }
        catch (System.Runtime.InteropServices.COMException) { }
        var mime = path == null ? null : Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".mp4" => "video/mp4",
            _ => LocalAudioMime(path)
        };
        string? error = !Ready ? $"Deck {name} is starting. Try again shortly."
            : !e.AllowedEffects.HasFlag(DragDropEffects.Copy) ? "Copy required. Release Shift and try again."
            : path == null ? "Drop just one audio file."
            : mime == null ? "Unsupported file. Try WAV, MP3, FLAC or MP4 with audio."
            : null;
        if (error != null)
        {
            Feedback(error);
            if (drop) { pageStatus.Text = error; clearDropMessage.Start(); }
            return;
        }
        e.Effects = DragDropEffects.Copy;
        if (drop) _ = PrepareDrop(path!, mime!);
        else Feedback($"Release on {name} · Load paused");
    }

    // Never navigate the live deck or release its previous handle until validation succeeds.
    private async Task PrepareDrop(string path, string mime)
    {
        using var request = new CancellationTokenSource();
        pendingDrop = request;
        var token = request.Token;
        LocalDeckAudio? candidate = null;
        string failure = "Cannot read this local file. Check access or choose another file.";
        Feedback(pageStatus.Text = $"Deck {name} · Checking audio…");
        try
        {
            candidate = await Task.Run(() => LocalDeckAudio.Open(path, mime), token);
            token.ThrowIfCancellationRequested();
            failure = "Could not decode audio. Try a valid WAV, MP3 or FLAC.";
            if (mime == "audio/wav") await Task.Run(candidate.CheckWaveLength, token);
            if (mime == "video/mp4")
            {
                failure = "Could not decode MP4 audio. Choose a file with a supported audio track.";
                using var original = candidate;
                candidate = await Task.Run(() => original.ExtractAudio(Path.GetFileName(path), token), token);
            }
            token.ThrowIfCancellationRequested();
            if (!await CanDecode(candidate, token)) throw new InvalidDataException();
            token.ThrowIfCancellationRequested();
            if (!Ready) return;
            if (!NavigateLocal(candidate)) { Feedback(pageStatus.Text); clearDropMessage.Start(); return; }
            candidate = null;
            Feedback();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested)
            {
                pageStatus.Text = failure;
                Feedback(failure);
                clearDropMessage.Start();
            }
        }
        finally
        {
            candidate?.Dispose();
            if (pendingDrop == request) pendingDrop = null;
        }
    }

    private static readonly byte[] ProbeHtml = Encoding.UTF8.GetBytes("""
        <!doctype html><meta charset="utf-8"><audio muted preload="auto"></audio>
        <script>
        const a = document.querySelector('audio');
        a.oncanplay = () => document.title = Number.isFinite(a.duration) && a.duration > 0 ? 'ok' : 'error';
        a.onerror = () => document.title = 'error';
        a.src = '/track';
        </script>
        """);

    private async Task<bool> CanDecode(LocalDeckAudio track, CancellationToken token)
    {
        // Use the shipping decoder, with no script or data sent to the current document.
        var screen = (Grid)Browser.Parent;
        using var probe = new WebView2CompositionControl {
            Width = 2, Height = 2, IsHitTestVisible = false, Focusable = false, AllowExternalDrop = false
        };
        var host = new Border { Child = probe, Opacity = 0, IsHitTestVisible = false };
        screen.Children.Add(host);
        try
        {
            token.ThrowIfCancellationRequested();
            await probe.EnsureCoreWebView2Async(Environment);
            token.ThrowIfCancellationRequested();
            var core = probe.CoreWebView2;
            core.IsMuted = true;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (_, e) => ServeLocalAudio(e, track,
                Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) ? uri : null, probe: true);
            core.DocumentTitleChanged += (_, _) =>
            {
                if (core.DocumentTitle is "ok" or "error") result.TrySetResult(core.DocumentTitle == "ok");
            };
            core.Navigate($"https://{track.Host}{PlayerPath}");
            return await result.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
        }
        finally { screen.Children.Remove(host); }
    }

    private sealed partial class LocalDeckAudio
    {
        internal void CheckWaveLength()
        {
            using var input = OpenSlice(0, Length);
            Span<byte> header = stackalloc byte[12];
            input.ReadExactly(header);
            if (header[..4].SequenceEqual("RIFF"u8) &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) + 8L > Length)
                throw new InvalidDataException();
        }

        // For MP4 the player receives only decoded PCM. Never expose a video stream to Chromium.
        internal LocalDeckAudio ExtractAudio(string displayName, CancellationToken token)
        {
            using var input = OpenSlice(0, Length);
            Span<byte> header = stackalloc byte[12];
            input.ReadExactly(header);
            if (!header[4..8].SequenceEqual("ftyp"u8)) throw new InvalidDataException();
            input.Position = 0;
            using var reader = new StreamMediaFoundationReader(input, new MediaFoundationReader.MediaFoundationReaderSettings());
            var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite,
                FileShare.Read | FileShare.Delete, 65536, FileOptions.DeleteOnClose);
            using (var wav = new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(output), reader.WaveFormat))
            {
                var buffer = new byte[65536];
                int count;
                while ((count = reader.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (wav.Length + count > int.MaxValue - 4096) throw new InvalidDataException();
                    wav.Write(buffer, 0, count);
                }
                if (wav.Length == 0) throw new InvalidDataException();
            }
            var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, FileOptions.RandomAccess);
            try { return new LocalDeckAudio(handle, output.Length, "audio/wav", displayName); }
            catch { handle.Dispose(); throw; }
        }
    }
}
