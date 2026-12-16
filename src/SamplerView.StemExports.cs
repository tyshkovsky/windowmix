using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

namespace WindowMix;

public partial class SamplerView
{
    private readonly record struct StemLaneExport(SampleWave Wave, SampleRange Range, double Speed, StemGateSettings Gate, double GainDb);
    private (StemLaneExport Export, Task<SamplerRender> Result)? stemLaneRender;
    private (StemLaneExport Export, string Name, Task<string> File)? stemDragFile;

    private StemLaneExport CaptureStemLaneExport(SamplerStem stem)
    {
        if (!StemMixerActive || sample is not { } take || CurrentStemSet is not { } set)
            throw new InvalidOperationException("Open the stem mix first.");
        var range = Selection(take);
        var start = set.OriginalRange.StartFrame;
        var track = set.Items[Array.IndexOf(StemOrder, stem)];
        return new StemLaneExport(track.Wave, new SampleRange(range.StartFrame - start, range.EndFrame - start),
            Speed, track.Gate, track.GainDb);
    }

    private Task<SamplerRender> GetStemLaneRender(StemLaneExport export)
    {
        if (!export.Gate.Enabled && export.Speed == 1 && export.GainDb == 0)
            return Task.FromResult(new SamplerRender(export.Wave, export.Range));
        if (stemLaneRender is { } cached && cached.Export == export && !cached.Result.IsFaulted)
            return cached.Result;
        var render = Task.Run(() => StemDsp.RenderStem(export.Wave, export.Range, export.Speed, export.Gate, gainDb: export.GainDb));
        stemLaneRender = (export, render);
        return render;
    }

    private async void SaveStemLane(SamplerStem stem)
    {
        var dialog = new SaveFileDialog { Filter = "WAV audio (*.wav)|*.wav", DefaultExt = ".wav", FileName = StemExportName(stem) };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            await WriteStemLaneWav(stem, dialog.FileName);
            if (!closed) SamplerStatus.Text = $"Saved {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            if (!closed) SamplerStatus.Text = "Could not save this stem. " + ex.Message;
        }
    }

    private async Task WriteStemLaneWav(SamplerStem stem, string destination)
    {
        var rendered = await GetStemLaneRender(CaptureStemLaneExport(stem));
        await Task.Run(() => rendered.Wave.WriteWav(destination, rendered.Range, overwrite: true));
    }

    private string StemExportName(SamplerStem stem) => $"{Path.GetFileNameWithoutExtension(WavName())} - {stem}.wav";

    private async void DragStemLane(SamplerStem stem, SampleWaveform source)
    {
        if (!StemMixerActive || sample is not { } original || !TrimStart.IsEnabled) return;
        try
        {
            var export = CaptureStemLaneExport(stem);
            var name = StemExportName(stem);
            var pending = GetStemLaneDragPath(export, name);
            if (!pending.IsCompleted) SamplerStatus.Text = $"Preparing the {stem} WAV…";
            var path = await pending;
            if (closed || !StemMixerActive || !ReferenceEquals(sample, original) || !TrimStart.IsEnabled ||
                source.Visibility != Visibility.Visible || !source.IsVisible || CaptureStemLaneExport(stem) != export)
                return;
            if (testDropTarget is null && Mouse.LeftButton != MouseButtonState.Pressed)
            {
                SamplerStatus.Text = $"{stem} WAV ready. Grab the highlight again to drop it.";
                return;
            }
            if (SendSamplerDrop(source, CreateFileDrop(path)) == DragDropEffects.Copy)
                SamplerStatus.Text = $"Dropped {name}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            if (!closed) SamplerStatus.Text = "Could not drag this stem. " + ex.Message;
        }
    }

    private async Task<DataObject> PrepareStemLaneDrag(SamplerStem stem, string name) =>
        CreateFileDrop(await GetStemLaneDragPath(CaptureStemLaneExport(stem), name));

    private Task<string> GetStemLaneDragPath(StemLaneExport export, string name)
    {
        if (stemDragFile is { } cached && cached.Export == export && cached.Name == name &&
            (!cached.File.IsCompleted || cached.File.IsCompletedSuccessfully && File.Exists(cached.File.Result)))
            return cached.File;

        var file = WriteStemDrag(export, name);
        stemDragFile = (export, name, file);
        return file;
    }

    private async Task<string> WriteStemDrag(StemLaneExport export, string name)
    {
        var rendered = await GetStemLaneRender(export);
        return await Task.Run(() => WriteDragFile(dragFolder, name, rendered.Wave, rendered.Range));
    }

    private void ResetStemLaneExportCache()
    {
        stemLaneRender = null;
        stemDragFile = null;
    }
}
