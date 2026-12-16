namespace WindowMix;

public partial class SamplerView
{
    internal void LoadAppearanceFixture(SampleWave fixture, SamplePeak[] peaks)
    {
        CaptureSource.SelectedIndex = (int)SampleCaptureSource.Mix;
        LoadSample(fixture, peaks, SampleCaptureSource.Mix);
        SampleName.Text = "Night drive";
        PreviewSpeed.Value = .9;
        SetSelectionFrames(fixture, fixture.FrameCount / 5, fixture.FrameCount * 3 / 4);
        SamplerStatus.Text = "Recording ready.";
        UpdateButtons();
    }

    internal (SampleWave? Take, SampleRange? Trim, string Name, double Speed, SampleCapture? Capture) ReadAppearanceState() =>
        (sample, sample is { } take ? Selection(take) : null, SampleName.Text, PreviewSpeed.Value, recording);

    internal bool AppearanceRecordingHasSignal => Waveform.HasLiveSignal && Waveform.CapturedSeconds > .1;

    internal Task BeginAppearanceRecording() => BeginRecording();

    internal Task StopAppearanceRecording() => FinishRecording();
}
