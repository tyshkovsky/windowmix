using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

public partial class SamplerView
{
    private readonly Dictionary<SamplerStem,Button> noteButtons = [];
    private bool mapping;
    private Func<NoteMapWindow,NoteMap,Task>? inspectPitch;
    private Action<NoteMapWindow,NoteMap>? inspectMap;

    private async void MapSelection(object sender,RoutedEventArgs e)
    {
        if (StemMixerActive && CurrentStemSet?.Solo is null or SamplerStem.Drums)
        {
            SamplerStatus.Text = "Choose Map Notes on Vocals, Bass or Other, or solo one of those lanes.";
            return;
        }
        await OpenNotes(StemMixerActive ? CurrentStemSet?.Solo : null);
    }

    private async Task OpenNotes(SamplerStem? lane)
    {
        if (mapping || !CanBrowseLanes || sample is not { } take || lane == SamplerStem.Drums) return;
        if (rollingStop != null)
        {
            SamplerStatus.Text = "Disarm Windows Output before opening Map Notes to keep previews out of the recording.";
            return;
        }
        mapping = true;
        try
        {
            StopPreview();
            var range = Selection(take);
            var speed = Speed;
            var group = CurrentStemSet;
            var revision = stemMixRevision;
            var label = lane?.ToString() ?? "Raw take";
            SamplerStatus.Text = $"Analyzing {label}…";
            var audio = lane is { } stem ? await GetStemLaneRender(CaptureStemLaneExport(stem))
                : await GetRender(take,range,speed,null);
            var data = await Task.Run(() => NoteMap.Analyze(audio));
            if (closed) return;
            if (rollingStop != null || sample != take || !CanBrowseLanes || Selection(take) != range || Speed != speed ||
                CurrentStemSet != group || revision != stemMixRevision || StemMixerActive != lane.HasValue)
            {
                SamplerStatus.Text = "Selection changed. Map the new region again.";
                return;
            }
            StopPreview();
            var editor = new NoteMapWindow(data,audio,label,dragFolder) { Owner = Window.GetWindow(this) };
            SamplerStatus.Text = $"{label} · {data.Notes.Count} suggested notes. Audio unchanged.";
            if (inspectMap == null && inspectPitch == null) editor.ShowDialog();
            else
            {
                editor.Show();
                try
                {
                    await editor.Dispatcher.InvokeAsync(editor.UpdateLayout,System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    if (inspectPitch != null) await inspectPitch(editor,data);
                    else inspectMap!(editor,data);
                }
                finally { if (editor.IsVisible) editor.Close(); }
            }
            if (editor.NewTake is { } corrected && !closed && sample==take && CanBrowseLanes)
            {
                var peaks=corrected.GetEnvelope(640);
                CommitSession("Render pitch edits", () =>
                {
                    RememberCurrentTake(corrected);
                    LoadSample(corrected,peaks,takeSource);
                    PreviewSpeed.Value=1;
                    SampleName.Text=label+" pitch edit";
                    undoIndex=0;
                    showingGrab=false;
                    RefreshHistoryPicker();
                });
                UpdateButtons();
                SamplerStatus.Text="Pitch edits rendered to a new take. Save or drag the WAV, or restore the original from history.";
            }
        }
        catch (Exception ex) { SamplerStatus.Text = "Could not map notes. " + ex.Message; }
        finally { mapping = false; }
    }
}
