namespace WindowMix;

internal readonly record struct StemClip(int Id, int SourceStart, int Start, int Length);

internal sealed class ClipLayout
{
    internal const int MaximumClips = 128;
    private readonly int frameCount;
    private readonly StemClip[] clips;

    internal ClipLayout(int frameCount) : this(frameCount, [new StemClip(1, 0, 0, frameCount)])
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameCount);
    }

    private ClipLayout(int frameCount, StemClip[] clips)
    {
        this.frameCount = frameCount;
        this.clips = clips;
        Clips = Array.AsReadOnly(clips);
    }

    // Both the waveform and the rendered audio use this order from back to front.
    internal IReadOnlyList<StemClip> Clips { get; }

    internal ClipLayout Split(int id, int atFrame)
    {
        var index = IndexOf(id);
        var clip = clips[index];
        if (atFrame <= clip.Start || atFrame >= clip.Start + clip.Length)
            throw new ArgumentOutOfRangeException(nameof(atFrame), atFrame, "Split inside the clip's timeline range.");
        if (clips.Length >= MaximumClips)
            throw new InvalidOperationException($"A lane can contain up to {MaximumClips} clips.");

        var leftLength = atFrame - clip.Start;
        var updated = new StemClip[clips.Length + 1];
        clips.AsSpan(0, index).CopyTo(updated);
        updated[index] = clip with { Length = leftLength };
        updated[index + 1] = new StemClip(updated.Length, clip.SourceStart + leftLength, atFrame, clip.Length - leftLength);
        // Splitting retains the original clip's stacking priority on both sides.
        clips.AsSpan(index + 1).CopyTo(updated.AsSpan(index + 2));
        return new ClipLayout(frameCount, updated);
    }

    internal ClipLayout Move(int id, int newStart)
    {
        var index = IndexOf(id);
        var clip = clips[index];
        var start = Math.Clamp(newStart, 0, frameCount - clip.Length);
        if (start == clip.Start) return this;

        var updated = new StemClip[clips.Length];
        clips.AsSpan(0, index).CopyTo(updated);
        clips.AsSpan(index + 1).CopyTo(updated.AsSpan(index));
        updated[^1] = clip with { Start = start };
        return new ClipLayout(frameCount, updated);
    }

    internal SampleWave Render(SampleWave source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.FrameCount != frameCount)
            throw new ArgumentException("The source and clip lane must have the same number of frames.", nameof(source));

        // Splits partition the source. When all pieces sit at their original positions,
        // the lane is identical to the existing PCM buffer.
        if (Array.TrueForAll(clips, static clip => clip.Start == clip.SourceStart)) return source;

        var frameBytes = source.Channels * (SampleWave.BitsPerSample / 8);
        var pcm = new byte[checked(frameCount * frameBytes)];
        foreach (var clip in clips)
        {
            using var input = source.OpenPcmStream(new SampleRange(clip.SourceStart, clip.SourceStart + clip.Length));
            input.ReadExactly(pcm.AsSpan(clip.Start * frameBytes, clip.Length * frameBytes));
        }
        return new SampleWave(pcm, source.SampleRate, source.Channels);
    }

    private int IndexOf(int id)
    {
        for (var index = 0; index < clips.Length; index++)
            if (clips[index].Id == id) return index;
        throw new ArgumentOutOfRangeException(nameof(id), id, "The clip does not belong to this layout.");
    }
}
