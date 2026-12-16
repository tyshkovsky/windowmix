using System.Windows;
using System.Windows.Threading;

namespace WindowMix;

public partial class SamplerView
{
    private readonly DispatcherTimer rollingTimer = new() { Interval = TimeSpan.FromMilliseconds(65) };
    private Func<SampleCaptureSource, SamplerLocalTap[]>? selectLocal;
    private SamplerLocalTap[] taps = [];
    private SamplerRollingCapture? ring;
    private Task? draining;

    internal event Action<SamplerRollingCapture?>? RollingChanged;

    internal void EnableRolling(BrowserDeck a, BrowserDeck b, Func<float> gainA, Func<float> gainB)
    {
        selectLocal = source => source switch
        {
            SampleCaptureSource.DeckA => [new(a, false, gainA)],
            SampleCaptureSource.DeckB => [new(b, true, gainB)],
            SampleCaptureSource.Mix => [new(a, false, gainA), new(b, true, gainB)],
            _ => throw new InvalidOperationException("Choose a local source.")
        };
        EnableCaptureControls();
    }

    private void EnableCaptureControls()
    {
        ArmRecent.Visibility = Visibility.Visible;
        CaptureSource.SelectionChanged += (_, _) => SelectInput();
        rollingTimer.Tick += async (_, _) => await DrainRolling();
        SamplerStatus.Text = "Arm 30 s keeps local files in memory. Mix requires two local decks.";
    }

    private async void ToggleRolling(object sender, RoutedEventArgs e)
    {
        if (ArmRecent.IsChecked != true) StopRolling("Rolling buffer cleared.");
        else await StartRolling();
    }

    private async Task StartRolling()
    {
        if (closed || ring != null || (!IsWindowsOutput && selectLocal == null)) return;
        var source = (SampleCaptureSource)CaptureSource.SelectedIndex;
        SamplerRollingCapture? started = null;
        try
        {
            taps = IsWindowsOutput ? [] : selectLocal!(source);
            started = ring = new(source, () => ProcessLoopback.ClockSeconds);
            ArmRecent.Content = "Arming…";
            if (IsWindowsOutput) await ArmOutput(started);
            else await Task.WhenAll(taps.Select(t => t.Start())).WaitAsync(TimeSpan.FromSeconds(4));
            if (ring != started) return;
            RollingChanged?.Invoke(started);
            SetHistorySource(started.Snapshot);
            SamplerStatus.Text = IsWindowsOutput ? "Windows Output armed. Grab creates a take. Disarm to preview or record manually." : "Armed · local files only. Grab creates a take. Disarm clears the buffer.";
            rollingTimer.Start();
            await DrainRolling();
        }
        catch (Exception ex)
        {
            if (ring == started) StopRolling("Could not arm. " + ex.Message);
        }
    }

    internal void CheckRollingSource()
    {
        if (taps.Any(t => !t.Valid)) StopRolling("Local file changed. Buffer cleared.");
    }

    private Task DrainRolling()
    {
        if (draining is { IsCompleted: false }) return draining;
        return draining = ring is { } current ? PullLocal(current) : Task.CompletedTask;
    }

    private async Task PullLocal(SamplerRollingCapture current)
    {
        try
        {
            await Task.WhenAll(taps.Select(t => t.Drain(current))).WaitAsync(TimeSpan.FromSeconds(3));
            if (ring != current) return;
            UpdateOutputLevel();
            var caption = taps.Any(t => t.Waiting) ? "● ARMED · Press play" : $"● ARMED  {current.Seconds:00} s";
            if (!Equals(ArmRecent.Content, caption)) ArmRecent.Content = caption;
        }
        catch (Exception)
        {
            if (ring == current) StopRolling("Local capture interrupted. Buffer cleared. Arm again.");
        }
    }

    internal void StopRolling(string? message = null)
    {
        if (selectLocal == null && ring == null && ArmRecent.IsChecked != true) return;
        var wasActive = ArmRecent.IsChecked == true || ring != null;
        rollingTimer.Stop();
        if (rollingStop is { } stop)
        {
            rollingStop = null;
            stop.Cancel();
            if (outputWorker != null) _ = outputWorker.ContinueWith(_ => stop.Dispose(),TaskScheduler.Default);
            outputWorker = null;
            outputSession = null;
            OutputPermission.IsChecked = false;
        }
        grabFromHistory = null;
        if (ring != null) RollingChanged?.Invoke(null);
        ring?.Dispose();
        ring = null;
        draining = null;
        foreach (var tap in taps) tap.Stop();
        taps = [];
        ArmRecent.IsChecked = false;
        ArmRecent.Content = "Arm 30 s";
        if (wasActive && !closed)
        {
            SamplerStatus.Text = message ?? "Rolling buffer cleared.";
            UpdateButtons();
        }
    }
}
