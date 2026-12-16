using System.Windows;

namespace WindowMix;

public partial class SamplerView
{
    private Func<SampleCaptureSource, SampleWave>? grabFromHistory;
    private bool grabbing;
    private bool showingGrab;
    private SampleCaptureSource takeSource;
    private SamplerEdit? manualTake;

    internal void SetHistorySource(Func<SampleCaptureSource, SampleWave> grab)
    {
        grabFromHistory = grab;
        UpdateButtons();
    }

    private async void GrabRecent(object sender, RoutedEventArgs e) => await GrabRecentSample();

    private async Task GrabRecentSample()
    {
        if (grabFromHistory is not { } grab || grabbing || recording is not null || connecting is not null || finishing) return;
        CancelStemSplit();
        var source = (SampleCaptureSource)CaptureSource.SelectedIndex;
        grabbing = true;
        UpdateButtons();
        try
        {
            var (take, peaks) = await Task.Run(() =>
            {
                var buffered = grab(source);
                return (buffered, buffered.GetEnvelope(640));
            });
            if (closed) return;
            if (!showingGrab && sample is { } current)
                manualTake = CaptureOriginalEdit(current);
            LoadSample(take, peaks, source);
            showingGrab = true;
            SampleName.Text += " recent";
            SamplerStatus.Text = $"Grabbed {take.DurationSeconds:0.0} seconds from the selected source.";
        }
        catch (Exception ex)
        {
            if (!closed) SamplerStatus.Text = "Could not grab recent audio. " + ex.Message;
        }
        finally
        {
            grabbing = false;
            if (!closed) UpdateButtons();
        }
    }

    private void RestoreManualRecording(object sender, RoutedEventArgs e)
    {
        if (manualTake is not { } recorded || !showingGrab || grabbing || finishing || recording is not null || connecting is not null) return;
        manualTake = null;
        showingGrab = false;
        CaptureSource.SelectedIndex = (int)recorded.Source;
        LoadSample(recorded.Take, recorded.Peaks, recorded.Source);
        SampleName.Text = recorded.Name;
        PreviewSpeed.Value = recorded.Speed;
        SetSelectionFrames(recorded.Take, recorded.Range.StartFrame, recorded.Range.EndFrame);
        SamplerStatus.Text = "Manual recording restored.";
        UpdateButtons();
    }
}
