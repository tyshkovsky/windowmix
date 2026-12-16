using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using NAudio.Wave;

namespace WindowMix;

internal enum SamplerStem { Vocals, Drums, Bass, Other }

internal static class StemSeparator
{
    private const string SetupMessage = "Run the optional Set-Up-Stems.ps1 from the WindowMix ZIP, then try again.";
    private const string WorkerResource = "WindowMix.StemWorker";

    internal static Task<IReadOnlyDictionary<SamplerStem, SampleWave>> SplitAsync(SampleWave take, SampleRange range,
        IProgress<double>? progress, CancellationToken token) =>
        Task.Run(() => SplitCoreAsync(take, range, progress, token), token);

    private static async Task<IReadOnlyDictionary<SamplerStem, SampleWave>> SplitCoreAsync(SampleWave take,
        SampleRange range, IProgress<double>? progress, CancellationToken token)
    {
        var configured = Environment.GetEnvironmentVariable("WINDOWMIX_STEMS_HOME");
        var tools = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowMix", "StemTools")
            : Path.GetFullPath(configured);
        var python = Path.Combine(tools, "venv", "Scripts", "python.exe");
        var weights = Path.Combine(tools, "models", "umxhq");
        if (!File.Exists(python) || !Directory.Exists(weights))
            throw new InvalidOperationException("The local stem backend is unavailable. " + SetupMessage);

        var job = Directory.CreateTempSubdirectory("WindowMix-stems-");
        try
        {
            token.ThrowIfCancellationRequested();
            var input = Path.Combine(job.FullName, "selected.wav");
            var script = Path.Combine(job.FullName, "windowmix-stems.py");
            var output = Directory.CreateDirectory(Path.Combine(job.FullName, "output")).FullName;
            take.WriteWav(input, range);
            using (var worker = typeof(StemSeparator).Assembly.GetManifestResourceStream(WorkerResource)
                ?? throw new InvalidOperationException("The stem runner is missing from this build."))
            using (var target = File.Create(script))
                await worker.CopyToAsync(target, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();

            var start = new ProcessStartInfo(python)
            {
                WorkingDirectory = job.FullName,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in new[] { "-I", "-u", script, "--weights", weights, "--input", input, "--output", output })
                start.ArgumentList.Add(argument);

            using var process = new Process { StartInfo = start };
            try
            {
                if (!process.Start()) throw new InvalidOperationException("The stem process could not start.");
            }
            catch (Win32Exception ex)
            {
                throw new InvalidOperationException("The local stem backend could not start. " + SetupMessage, ex);
            }
            try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
            var stdout = ReadProgressAsync(process.StandardOutput, progress);
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                if (!process.HasExited)
                {
                    try { process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) when (process.HasExited) { }
                }
                await process.WaitForExitAsync().ConfigureAwait(false);
                throw;
            }
            finally { await Task.WhenAll(stdout, stderr).ConfigureAwait(false); }
            if (process.ExitCode != 0)
                throw new InvalidOperationException("Stem splitting could not finish. Check the local model installation and try a shorter selection. " + SetupMessage);

            var stems = new Dictionary<SamplerStem, SampleWave>();
            foreach (var stem in Enum.GetValues<SamplerStem>())
            {
                token.ThrowIfCancellationRequested();
                var name = stem.ToString().ToLowerInvariant() + ".wav";
                stems.Add(stem, ReadStem(Path.Combine(output, name), take, range.FrameCount));
            }
            progress?.Report(1);
            return stems;
        }
        finally
        {
            try { job.Delete(recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static SampleWave ReadStem(string path, SampleWave take, int frames)
    {
        using var wav = new WaveFileReader(path);
        var format = wav.WaveFormat;
        var byteCount = checked(frames * take.Channels * sizeof(short));
        if (format.Encoding != WaveFormatEncoding.Pcm || format.BitsPerSample != SampleWave.BitsPerSample ||
            format.SampleRate != take.SampleRate || format.Channels != take.Channels || wav.Length != byteCount)
            throw new InvalidDataException("The stem backend returned audio outside the selected format or duration.");
        var pcm = new byte[byteCount];
        wav.ReadExactly(pcm);
        return new SampleWave(pcm, take.SampleRate, take.Channels);
    }

    private static async Task ReadProgressAsync(StreamReader stream, IProgress<double>? progress)
    {
        while (await stream.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (progress is null || line.Length == 0 || line.Length > 1024 || line[0] != '{') continue;
            try
            {
                using var message = JsonDocument.Parse(line);
                if (message.RootElement.ValueKind == JsonValueKind.Object &&
                    message.RootElement.TryGetProperty("progress", out var value) && value.ValueKind == JsonValueKind.Number &&
                    value.TryGetDouble(out var fraction) && double.IsFinite(fraction))
                    progress.Report(Math.Clamp(fraction, 0, .99));
            }
            catch (JsonException) { }
        }
    }
}
