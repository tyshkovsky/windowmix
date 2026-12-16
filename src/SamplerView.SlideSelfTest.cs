using System.Windows;
using System.Windows.Input;

namespace WindowMix;

public partial class SamplerView
{
    private async Task CheckSlideGestures(SamplerHost host, SampleWave take)
    {
        if (host.IsPoppedOut || Window.GetWindow(this) is not { } docked)
            throw new InvalidOperationException("The slide test must start with the Sampler docked.");
        var previousRange = Selection(take);
        var previousCue = cueFrame;
        var previousSpeed = PreviewSpeed.Value;
        try
        {
            PreviewSpeed.Value = 1;
            await CheckSlideGesturesInHost(take);
            host.PopOut();
            if (!host.IsPoppedOut || Window.GetWindow(this) is not { } floating || floating == docked)
                throw new InvalidOperationException("The slide test could not open the floating Sampler.");
            floating.UpdateLayout();
            await CheckSlideGesturesInHost(take);
        }
        finally
        {
            testDropTarget = null;
            host.Dock();
            SetSelectionFrames(take, previousRange.StartFrame, previousRange.EndFrame);
            if (previousCue is { } frame) PlaceCue(frame / (double)take.FrameCount);
            else ResetCue();
            PreviewSpeed.Value = previousSpeed;
        }
    }

    private async Task CheckSlideGesturesInHost(SampleWave take)
    {
        var wave = Waveform;
        var width = wave.ActualWidth;
        var height = wave.ActualHeight;
        if (!wave.IsVisible || width < 100 || height < 12)
            throw new InvalidOperationException("The waveform is not laid out for the slide gesture test.");

        Point At(double fraction) => new(width * fraction, height * .5);
        var positions = new SampleRange(take.FrameCount / 5 + 1, take.FrameCount * 4 / 5);
        void SetRange() => SetSelectionFrames(take, positions.StartFrame, positions.EndFrame);
        var samplesInRange = positions.FrameCount;

        void Begin(Point point, ModifierKeys modifiers = ModifierKeys.None)
        {
            if (!wave.BeginPointerGesture(point, modifiers))
                throw new InvalidOperationException("The waveform rejected the start of a pointer gesture.");
        }

        var attempts = new List<(SampleWaveform Source, DataObject Data)>();
        var nextDrop = DragDropEffects.None;
        testDropTarget = (source, data) =>
        {
            attempts.Add((source, data));
            return nextDrop;
        };

        // Click inside, outside and on the edge. None of the clicks should edit the range.
        SetRange();
        foreach (var fraction in new[] { .45, .90, positions.StartFrame / (double)take.FrameCount })
        {
            var point = At(fraction);
            Begin(point);
            wave.CompletePointerGesture(point);
            if (Selection(take) != positions || cueFrame != (int)Math.Round(fraction * take.FrameCount))
                throw new InvalidOperationException("A plain waveform click did not place the cue without changing the trim.");
        }

        // A single delta is rounded even when one edge would otherwise land on an odd half-frame.
        var interior = At(.49);
        var halfFrameDestination = At(.49 + (take.FrameCount / 10 + .5) / take.FrameCount);
        Begin(interior);
        wave.MovePointerGesture(halfFrameDestination, true, ModifierKeys.None);
        var translated = Selection(take);
        if (translated.StartFrame <= positions.StartFrame || translated.FrameCount != samplesInRange)
            throw new InvalidOperationException("Sliding did not translate an exact number of source frames.");
        wave.MovePointerGesture(At(.02), true, ModifierKeys.None);
        if (Selection(take) != new SampleRange(0, samplesInRange))
            throw new InvalidOperationException("Sliding against the left boundary changed the selected length.");
        wave.MovePointerGesture(At(.98), true, ModifierKeys.None);
        var rightClamped = new SampleRange(take.FrameCount - samplesInRange, take.FrameCount);
        var slightlyOutside = new Point(width * .98, height + SystemParameters.MinimumVerticalDragDistance * .5);
        wave.MovePointerGesture(slightlyOutside, true, ModifierKeys.None);
        if (Selection(take) != rightClamped || attempts.Count != 0)
            throw new InvalidOperationException("Sliding against the right boundary changed the trim or exported too early.");

        var outside = new Point(width + SystemParameters.MinimumHorizontalDragDistance + 10, height * .5);
        wave.MovePointerGesture(outside, true, ModifierKeys.None);
        wave.MovePointerGesture(outside, true, ModifierKeys.None);
        wave.CompletePointerGesture(outside);
        await WaitForCondition(() => attempts.Count >= 1);
        if (attempts.Count != 1 || !ReferenceEquals(attempts[0].Source, wave) ||
            !SamplerFileDropCheck.Matches(attempts[0].Data, take, rightClamped) || Selection(take) != rightClamped)
            throw new InvalidOperationException("The cancelled file drop did not preserve the last valid slide range or exported it twice.");

        // Start another export from the selection interior and accept it.
        SetRange();
        nextDrop = DragDropEffects.Copy;
        Begin(interior);
        var finalPoint = At(.39);
        wave.MovePointerGesture(finalPoint, true, ModifierKeys.None);
        var exportedRange = Selection(take);
        wave.MovePointerGesture(outside, true, ModifierKeys.None);
        await WaitForCondition(() => attempts.Count >= 2);
        if (attempts.Count != 2 || !ReferenceEquals(attempts[1].Source, wave) ||
            !SamplerFileDropCheck.Matches(attempts[1].Data, take, exportedRange) ||
            exportedRange.FrameCount != samplesInRange || Selection(take) != exportedRange)
            throw new InvalidOperationException("A file drop from the highlight did not contain exactly the slid audio.");

        // Use the ordinary Save path as the reference for a pitched drag with a new range.
        PreviewSpeed.Value = 1.25;
        SetRange();
        Begin(interior);
        wave.MovePointerGesture(At(.62), true, ModifierKeys.None);
        var shifted = Selection(take);
        wave.MovePointerGesture(outside, true, ModifierKeys.None);
        await WaitForCondition(() => attempts.Count >= 3);
        var normal = System.IO.Path.Combine(dragFolder, "slide-reference.wav");
        await WriteSelectionWav(take, normal);
        var windowsFiles = attempts[2].Data.GetData(DataFormats.FileDrop) as string[]
            ?? throw new InvalidOperationException("The pitched WAV had no Windows file data.");
        var pitched = SamplerSpeed.Render(take, shifted, 1.25);
        if (attempts.Count != 3 || !SamplerFileDropCheck.Matches(attempts[2].Data, pitched.Wave, pitched.Range) ||
            !System.IO.File.ReadAllBytes(normal).SequenceEqual(System.IO.File.ReadAllBytes(windowsFiles.Single())))
            throw new InvalidOperationException("The pitched slide did not export the same WAV as Save.");
        attempts.RemoveAt(2);
        PreviewSpeed.Value = 1;

        // The mouse-up or capture-loss equivalent before export keeps the last edit.
        SetRange();
        Begin(interior);
        wave.MovePointerGesture(finalPoint, true, ModifierKeys.None);
        var lastValid = Selection(take);
        wave.MovePointerGesture(outside, false, ModifierKeys.None);
        wave.CompletePointerGesture(outside);
        if (Selection(take) != lastValid || attempts.Count != 2)
            throw new InvalidOperationException("Cancelling the pointer gesture started an export or changed the trim.");

        // A plain outside drag starts a new range, Shift can reselect inside, and a grip still trims.
        SetRange();
        Begin(At(.08));
        wave.MovePointerGesture(At(.56), true, ModifierKeys.None);
        wave.CompletePointerGesture(At(.56));
        if (Selection(take) != new SampleRange((int)Math.Round(.08 * take.FrameCount), (int)Math.Round(.56 * take.FrameCount)))
            throw new InvalidOperationException("Dragging outside the highlight did not create a new range.");
        Begin(At(.18), ModifierKeys.Shift);
        wave.MovePointerGesture(At(.44), true, ModifierKeys.Shift);
        wave.CompletePointerGesture(At(.44));
        Begin(At(.44));
        wave.MovePointerGesture(At(.62), true, ModifierKeys.None);
        wave.CompletePointerGesture(At(.62));
        if (Selection(take) != new SampleRange((int)Math.Round(.18 * take.FrameCount), (int)Math.Round(.62 * take.FrameCount)) ||
            attempts.Count != 2)
            throw new InvalidOperationException("Shift reselect or the trim grip no longer uses the expected range.");
    }
}
