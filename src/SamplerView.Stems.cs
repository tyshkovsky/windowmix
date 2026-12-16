using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

public partial class SamplerView
{
    private static readonly SamplerStem[] StemOrder = [SamplerStem.Vocals, SamplerStem.Drums, SamplerStem.Bass, SamplerStem.Other];
    private readonly ConditionalWeakTable<SampleWave, StemTakeSet> splitTakes = new();
    private SamplerEdit? originalStemEdit;
    private CancellationTokenSource? stemSplit;
    private bool settingStemSelector;
    private bool HasStemResults => CurrentStemSet is not null;

    private StemTakeSet? CurrentStemSet
    {
        get
        {
            var original = originalStemEdit?.Take ?? sample;
            return original is not null && splitTakes.TryGetValue(original, out var stems) ? stems : null;
        }
    }

    private readonly record struct SamplerEdit(SampleWave Take, SamplePeak[] Peaks, SampleRange Range, string Name,
        SampleCaptureSource Source, double Speed);

    private sealed record StemWave(SampleWave Wave, SamplePeak[] Peaks);
    private sealed record StemTakeSet(SampleRange OriginalRange, StemWave[] Items);

    private SamplerEdit CaptureOriginalEdit(SampleWave take) =>
        originalStemEdit ?? new SamplerEdit(take, finishedPeaks, Selection(take), SampleName.Text, takeSource, Speed);

    private async void ToggleStemSplit(object sender, RoutedEventArgs e)
    {
        if (stemSplit is not null)
        {
            CancelStemSplit();
            SetStemStatus("Canceling stem separation…");
            UpdateStemControls();
            return;
        }
        await SplitCurrentSelection();
    }

    private async Task SplitCurrentSelection()
    {
        if (sample is not { } take || originalStemEdit.HasValue || stemSplit is not null ||
            recording is not null || connecting is not null || finishing || grabbing || closed) return;

        var range = Selection(take);
        using var request = new CancellationTokenSource();
        stemSplit = request;
        StemProgress.Value = 0;
        SetStemStatus("Splitting the selected audio…");
        UpdateStemControls();
        try
        {
            var readingBackendProgress = true;
            var progress = new Progress<double>(value =>
            {
                if (!closed && readingBackendProgress && ReferenceEquals(stemSplit, request) &&
                    !request.IsCancellationRequested && double.IsFinite(value))
                    StemProgress.Value = .9 * Math.Clamp(value, 0, 1);
            });
            var waves = await StemSeparator.SplitAsync(take, range, progress, request.Token);
            readingBackendProgress = false;
            request.Token.ThrowIfCancellationRequested();
            if (closed || !ReferenceEquals(sample, take)) return;
            StemProgress.Value = .9;
            SetStemStatus("Preparing stem waveforms…");
            var separated = await Task.Run(() => CollectStems(take, range, waves, request.Token), request.Token);
            if (closed || !ReferenceEquals(sample, take) || request.IsCancellationRequested) return;

            splitTakes.Remove(take);
            splitTakes.Add(take, separated);
            SetStemStatus($"Split ready for {OriginalStemTimes(take, range)}. Choose a stem.");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (!closed && ReferenceEquals(sample, take)) SetStemStatus("Split canceled.");
        }
        catch (Exception ex)
        {
            if (!closed && ReferenceEquals(sample, take) && !request.IsCancellationRequested)
                SetStemStatus("Could not split the selection. " + ex.Message);
        }
        finally
        {
            stemSplit = null;
            if (!closed) UpdateStemControls();
        }
    }

    private static StemTakeSet CollectStems(SampleWave original, SampleRange range,
        IReadOnlyDictionary<SamplerStem, SampleWave> waves, CancellationToken token)
    {
        var stems = new StemWave[StemOrder.Length];
        for (var index = 0; index < stems.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            if (!waves.TryGetValue(StemOrder[index], out var stem) || stem.FrameCount != range.FrameCount ||
                stem.SampleRate != original.SampleRate || stem.Channels != original.Channels)
                throw new InvalidDataException("A stem did not match the selected audio.");
            stems[index] = new StemWave(stem, stem.GetEnvelope(640));
        }
        return new StemTakeSet(range, stems);
    }

    private void StemSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (settingStemSelector || sample is not { } current || CurrentStemSet is not { } set ||
            recording is not null || connecting is not null || finishing || grabbing || stemSplit is not null)
            return;
        var index = StemSelector.SelectedIndex;
        if (index < 0 || index > StemOrder.Length) return;

        var original = CaptureOriginalEdit(current);
        var isStemSwitch = originalStemEdit.HasValue;
        var relativeSelection = isStemSwitch ? Selection(current) : current.FullRange;
        StopPreview();
        CancelRender();
        if (index == 0)
        {
            originalStemEdit = null;
            DisplaySample(original.Take, original.Peaks, original.Source);
            SampleName.Text = original.Name;
            PreviewSpeed.Value = original.Speed;
            SetSelectionFrames(original.Take, original.Range.StartFrame, original.Range.EndFrame);
            SetStemStatus($"Stems are available for {OriginalStemTimes(original.Take, set.OriginalRange)}.");
        }
        else
        {
            var stem = set.Items[index - 1];
            originalStemEdit = original;
            DisplaySample(stem.Wave, stem.Peaks, original.Source);
            SampleName.Text = $"{original.Name} - {StemOrder[index - 1]}";
            var range = isStemSwitch ? relativeSelection : stem.Wave.FullRange;
            SetSelectionFrames(stem.Wave, range.StartFrame, range.EndFrame);
            SetStemStatus($"{StemOrder[index - 1]} from {OriginalStemTimes(original.Take, set.OriginalRange)} of the original.");
        }
        UpdateButtons();
    }

    private void ResetStemSource()
    {
        CancelStemSplit();
        originalStemEdit = null;
        settingStemSelector = true;
        StemSelector.SelectedIndex = 0;
        settingStemSelector = false;
        SetStemStatus("");
    }

    private void CancelStemSplit() => stemSplit?.Cancel();

    private static string OriginalStemTimes(SampleWave take, SampleRange range) =>
        FormatTime(range.StartFrame / (double)take.SampleRate, true) + "–" +
        FormatTime(range.EndFrame / (double)take.SampleRate, true);

    private void SetStemStatus(string status)
    {
        StemStatus.Text = status;
        StemStatus.Visibility = status.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateStemControls()
    {
        var processing = stemSplit is not null;
        var canUseSample = sample is not null && recording is null && connecting is null && !finishing && !grabbing;
        StemProgress.Visibility = processing ? Visibility.Visible : Visibility.Collapsed;
        StemSelector.Visibility = HasStemResults ? Visibility.Visible : Visibility.Collapsed;
        StemSelector.IsEnabled = canUseSample && !processing;
        SplitStemsButton.Content = processing ? "Cancel split" : "Split into stems";
        SplitStemsButton.IsEnabled = processing
            ? stemSplit is { IsCancellationRequested: false }
            : canUseSample && !originalStemEdit.HasValue;
    }
}
