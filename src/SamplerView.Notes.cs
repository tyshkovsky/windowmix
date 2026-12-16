using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

public partial class SamplerView
{
    private readonly Dictionary<SamplerStem,Button> noteButtons = [];
    private bool mapping;
    private NoteMapWindow? noteEditor;
    private bool MapPlaybackBlocked => rollingStop!=null || connecting!=null || recording!=null || finishing;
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
        if (noteEditor is { } existing)
        {
            if (existing.WindowState==WindowState.Minimized) existing.WindowState=WindowState.Normal;
            SamplerStatus.Text="Map Notes is open in its own window. Export your edits and close it before mapping a new region.";
            return;
        }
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
            var audio = lane is { } stem ? await GetStemLaneRender(CaptureStemLaneExport(stem) with { GainDb = 0 })
                : await GetRender(take,range,speed,null);
            var data = await Task.Run(() => NoteMap.Analyze(audio));
            if (closed) return;
            // Keep the rendered snapshot for MIDI and audition. Only a matching
            // live sampler context may receive a new corrected take.
            bool MatchesSource() => !closed && !MapPlaybackBlocked && sample==take && CanBrowseLanes &&
                Selection(take)==range && Speed==speed && CurrentStemSet==group &&
                revision==stemMixRevision && StemMixerActive==lane.HasValue;
            if (!MatchesSource())
            {
                SamplerStatus.Text = "Selection changed. Map the new region again.";
                return;
            }
            StopPreview();
            // The pop-out can be destroyed on docking. An independent window
            // survives that transition and can sit behind the main mixer.
            var editor = new NoteMapWindow(data,audio,label,dragFolder)
            {
                ShowActivated=false, WindowStartupLocation=WindowStartupLocation.CenterScreen,
                BeforeAudition=() =>
                {
                    if (closed || MapPlaybackBlocked)
                        throw new InvalidOperationException("Stop recording or disarm Windows Output before auditioning.");
                    StopPreview();
                },
                KeepTake=corrected =>
                {
                    if (!MatchesSource())
                        throw new InvalidOperationException("Sampler source changed or busy. Return to the mapped region or export MIDI and remap.");
                    StopPreview();
                    CommitPitchTake(corrected,label);
                }
            };
            editor.Closed += (_,_) => { if (noteEditor==editor) noteEditor=null; };
            noteEditor=editor;
            try { editor.Show(); }
            catch { noteEditor=null; throw; }
            SamplerStatus.Text = $"{label} · {data.Notes.Count} suggested notes. Map Notes uses a snapshot of this region.";
            if (inspectMap != null || inspectPitch != null)
            {
                try
                {
                    await editor.Dispatcher.InvokeAsync(editor.UpdateLayout,System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    if (inspectPitch != null) await inspectPitch(editor,data);
                    else inspectMap!(editor,data);
                }
                finally { if (editor.IsVisible) editor.Close(); }
            }
        }
        catch (Exception ex) { SamplerStatus.Text = "Could not map notes. " + ex.Message; }
        finally { mapping = false; }
    }

    private void CommitPitchTake(SampleWave corrected,string label)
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
