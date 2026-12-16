using System.Windows;

namespace WindowMix;

public partial class SamplerView
{
    private WindowsOutput outputInput = new();
    private OutputEndpoint? endpoint;
    private OutputSession? outputSession;
    private CancellationTokenSource? rollingStop;
    private Task? outputWorker;
    private bool IsWindowsOutput => CaptureSource.SelectedIndex == (int)SampleCaptureSource.WindowsOutput;
    private bool OutputAllowed => endpoint != null && OutputPermission.IsChecked == true;

    private void SelectInput()
    {
        StopRolling("Source changed. Arm again to start fresh.");
        OutputPanel.Visibility = IsWindowsOutput ? Visibility.Visible : Visibility.Collapsed;
        ArmRecent.ToolTip = IsWindowsOutput
            ? "Keep the last 30 seconds from this playback device in RAM. Disarm before manual recording."
            : "Keep up to 30 seconds from permitted local files in RAM.";
        endpoint = null;
        OutputPermission.IsChecked = false;
        if (IsWindowsOutput) RefreshOutputDevice(this,new RoutedEventArgs());
        else UpdateButtons();
    }

    private void RefreshOutputDevice(object sender,RoutedEventArgs e)
    {
        if (!IsWindowsOutput || ring != null || recording != null || connecting != null) return;
        OutputPermission.IsChecked = false;
        endpoint = null;
        try
        {
            endpoint = outputInput.Default();
            OutputName.Text = "Default · " + endpoint.Name;
            SamplerStatus.Text = "This device includes app sounds and alerts. Record only with permission. ASIO may bypass this mix.";
        }
        catch (Exception)
        {
            OutputName.Text = "No default playback device";
            SamplerStatus.Text = "Connect a playback device and click Refresh.";
        }
        OutputName.ToolTip = OutputName.Text;
        UpdateButtons();
    }

    private void ConfirmOutput(object sender,RoutedEventArgs e) => UpdateButtons();

    private void RefreshOutputControls()
    {
        ArmRecent.IsEnabled = !IsWindowsOutput || (OutputAllowed && recording == null && connecting == null && !finishing);
        if (!IsWindowsOutput) return;
        bool active = recording != null || connecting != null || ring != null;
        RefreshEndpoint.IsEnabled = !active && !finishing;
        OutputPermission.IsEnabled = endpoint != null && RefreshEndpoint.IsEnabled;
        RecordButton.IsEnabled &= recording != null || (OutputAllowed && ring == null);
        ContinueButton.IsEnabled &= OutputAllowed && ring == null;
        if (rollingStop != null) PreviewButton.IsEnabled = FromHereButton.IsEnabled = false;
        OutputState.Text = recording != null ? "● REC" : connecting != null ? "Starting" :
            ring == null ? "Idle" : grabFromHistory == null ? "Arming" : "● ARMED";
        if (!active) OutputLevel.Value = 0;
    }

    private void UpdateOutputLevel()
    {
        if (IsWindowsOutput && outputSession != null)
            OutputLevel.Value = Math.Max(outputSession.TakeLevel(), OutputLevel.Value*.65);
    }

    private Task<SampleCapture> BeginOutputRecording(CancellationToken token)
    {
        if (!OutputAllowed || ring != null) throw new InvalidOperationException("Confirm the playback device first.");
        outputSession = new(outputInput,endpoint!);
        return SampleCapture.StartOutputAsync(outputSession,token);
    }

    private async Task ArmOutput(SamplerRollingCapture target)
    {
        if (!OutputAllowed || recording != null || connecting != null)
            throw new InvalidOperationException("Confirm the playback device first.");
        noteEditor?.Stop();
        StopPreview();
        var session = outputSession = new OutputSession(outputInput,endpoint!);
        var cancel = rollingStop = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        UpdateButtons();
        outputWorker = Task.Factory.StartNew(() =>
        {
            try
            {
                if (cancel.IsCancellationRequested) return;
                session.Read(0,cancel.Token.WaitHandle,() => ready.TrySetResult(),(samples,frames,time,gap) =>
                {
                    if (cancel.IsCancellationRequested) return;
                    long start = target.FrameAt(time);
                    if (start + frames <= 0) return;
                    if (start < 0) samples = samples.Slice((int)-start*2);
                    target.Push(false,samples,Math.Max(0,start));
                });
            }
            catch (Exception ex)
            {
                if (!ready.TrySetException(ex))
                    Dispatcher.InvokeAsync(() => {
                        if (ring == target) StopRolling("Windows Output stopped. Refresh the device. " + ex.Message);
                    });
            }
            finally
            {
                ready.TrySetCanceled();
            }
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    internal void HideCapture()
    {
        StopRolling();
        if (!IsWindowsOutput) return;
        if (connecting != null || recording != null) CancelRecording(this,new RoutedEventArgs());
        OutputPermission.IsChecked = false;
        UpdateButtons();
    }
}
