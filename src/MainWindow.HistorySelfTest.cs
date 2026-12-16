using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WindowMix;

public partial class MainWindow
{
    private async Task CheckHistorySession()
    {
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "test-profiles", "journal")).FullName;
        object report;
        var passed = false;
        try
        {
            CheckMixerHistory();
            history.Clear();
            var view = new SamplerView((_, t) => SampleCapture.StartSilentSelfTestAsync(t), folder,
                r => new SamplerView.SilentPreview(r)) { History = history };
            samplerHost = new SamplerHost(this, SamplerDock, view);
            samplerHost.Dock();
            Activate();
            await Dispatcher.InvokeAsync(UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var results = await view.VerifySharedEdits(samplerHost, Crossfader);
            HistoryToolbarButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Dispatcher.InvokeAsync(UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var reader = OwnedWindows.OfType<Window>().Single(w => w.Name == "EditHistoryWindow");
            RequireDeckCheck(reader.IsVisible && reader.FindName("HistoryActions") is ListBox list && list.Items.Count == history.Count && history.Count > 4,
                "The action history was not available.");
            var undoAt = history.Position;
            ApplicationCommands.Undo.Execute(null, reader);
            RequireDeckCheck(history.Position == undoAt - 1, "The history window did not undo an action.");
            ApplicationCommands.Redo.Execute(null, reader);
            RequireDeckCheck(history.Position == undoAt, "The history window did not redo an action.");
            reader.Close();
            var labels = history.Labels;
            for (var n = 0; n < EditHistory.Limit + 5; n++) history.Push("Boundary", () => { }, () => { });
            RequireDeckCheck(history.Count == EditHistory.Limit && history.Position == history.Count, "Unbounded history.");
            passed = true;
            report = new { passed, results, labels, historyWindow = true, bounded = true, mixer = true, deviceOutput = false };
        }
        catch (Exception ex) { report = new { passed, error = ex.ToString(), labels = history.Labels, history.Position }; }
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "history-self-test.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Application.Current.Shutdown(passed ? 0 : 1);
    }
}

public partial class SamplerView
{
    internal async Task<object> VerifySharedEdits(SamplerHost host, Slider crossfader)
    {
        var journal = History!;
        var take = MakeLoopTestWave(48000, 2);
        CommitCompletedTake(take, take.GetEnvelope(120), SampleCaptureSource.Mix, false);
        UpdateButtons();
        UpdateLayout();
        void Run(RoutedCommand command, UIElement target)
        {
            RequireStemCheck(command.CanExecute(null, target), "Missing command " + command.Name);
            command.Execute(null, target);
        }
        RequireStemCheck(journal.Count == 1, "Record New was not one transaction.");
        Run(ApplicationCommands.Undo, this);
        RequireStemCheck(sample is null && !PreviewButton.IsEnabled, "Undo of first take failed.");
        Run(ApplicationCommands.Redo, this);
        RequireStemCheck(ReferenceEquals(take, sample), "Redo of first take failed.");
        UpdateLayout();
        var w = Waveform.ActualWidth;
        var y = Waveform.ActualHeight / 2;
        RequireStemCheck(Waveform.BeginPointerGesture(new Point(w * .1, y), ModifierKeys.Shift), "Cannot start range gesture.");
        for (var i = 3; i <= 8; i++) Waveform.MovePointerGesture(new Point(w * i / 10, y), true, ModifierKeys.Shift);
        Waveform.CompletePointerGesture(new Point(.8 * w, y));
        var range = Selection(take);
        RequireStemCheck(journal.Count == 2 && range == new SampleRange(4800, 38400), "A waveform gesture was not one trim edit.");
        var fade = crossfader.Value;
        journal.BeginGesture(crossfader);
        for (var i = 1; i <= 6; i++) crossfader.Value = i * .1;
        journal.EndGesture(crossfader);
        var moved = crossfader.Value;
        RequireStemCheck(journal.Count == 3 && moved != fade, "Fader drag was not one action.");
        host.PopOut();
        var floating = Window.GetWindow(this)!;
        floating.UpdateLayout();
        Run(ApplicationCommands.Undo, this);
        RequireStemCheck(crossfader.Value == fade && Selection(take) == range, "Pop-out undo did not affect the mixer.");
        Run(ApplicationCommands.Undo, this);
        RequireStemCheck(Selection(take) == take.FullRange, "Trim undo did not restore the full range.");
        host.Dock();
        UpdateLayout();
        Run(ApplicationCommands.Redo, this);
        Run(ApplicationCommands.Redo, crossfader);
        RequireStemCheck(Selection(take) == range && moved == crossfader.Value, "Docked redo did not restore both changes.");
        var pos = journal.Position;
        SampleName.Focus();
        var old = SampleName.Text;
        SampleName.AppendText(" test");
        Run(ApplicationCommands.Undo, SampleName);
        RequireStemCheck(SampleName.Text == old && journal.Position == pos, "A text undo consumed a session action.");
        Focus();
        LoopToggle.IsChecked = true;
        PreviewSpeed.Value = 1.25;
        Run(ApplicationCommands.Undo, this);
        RequireStemCheck(Speed == 1 && LoopToggle.IsChecked == true && journal.CanRedo, "Undo sampler speed failed.");
        var originalGroup = new StemTakeSet(range, Enumerable.Range(1, 4)
            .Select(i => MakeLoopTestWave(range.FrameCount, i)).Select(wave => new StemTrack(wave, wave.GetEnvelope(150))).ToArray());
        CompleteStemSplit(take, originalGroup);
        RequireStemCheck(StemMixerActive && !journal.CanRedo, "A fresh edit retained a redo branch.");
        var lane = stemLanes[SamplerStem.Drums];
        ClickStemButton(lane.Mute);
        lane.Gate.IsChecked = true;
        lane.Threshold.Value = -24;
        EditClips.IsChecked = true;
        ToggleClipTools(this, new RoutedEventArgs());
        PickClip(SamplerStem.Vocals, 1, 12000);
        ClickStemButton(SplitClipButton);
        MoveClip(SamplerStem.Vocals, 2, 9000);
        var edited = originalGroup.Items[0];
        RequireStemCheck(edited.Layout.Clips[1].Start == 9000, "Test clip did not move.");
        var shifted = ReadStemSamples(edited.Wave, edited.Wave.FullRange);
        var newTake = MakeLoopTestWave(16000, 9);
        CommitCompletedTake(newTake, newTake.GetEnvelope(128), SampleCaptureSource.DeckA, false);
        UpdateButtons();
        Run(ApplicationCommands.Undo, this);
        RequireStemCheck(ReferenceEquals(CurrentStemSet, originalGroup) && StemMixerActive &&
            originalGroup.Items[1].Muted && originalGroup.Items[1].Gate == new StemGateSettings(true, -24),
            "Take undo lost a preceding group or routing.");
        Run(ApplicationCommands.Undo, this);
        RequireStemCheck(edited.Layout.Clips.Count == 2 && ReferenceEquals(edited.Original, edited.Wave), "Move undo failed.");
        Run(ApplicationCommands.Undo, this);
        RequireStemCheck(edited.Layout.Clips.Count == 1, "Split undo failed.");
        for (var i = 0; i < 4; i++) Run(ApplicationCommands.Undo, this);
        RequireStemCheck(!StemMixerActive && !HasStemResults && Selection(take) == range &&
            !originalGroup.Items[1].Muted && !originalGroup.Items[1].Gate.Enabled, "Stem history did not restore pre-split state.");
        for (var i = 0; i < 6; i++) Run(ApplicationCommands.Redo, this);
        RequireStemCheck(ReferenceEquals(CurrentStemSet, originalGroup) && ReadStemSamples(edited.Wave, edited.Wave.FullRange)
            .SequenceEqual(shifted) && originalGroup.Items[1].Gate.Enabled && originalGroup.Items[1].Muted, "Replayed edit PCM or gate differs.");
        Run(ApplicationCommands.Redo, this);
        RequireStemCheck(ReferenceEquals(sample, newTake), "Record New did not replay.");
        var appended = newTake.Append(newTake, 64000);
        CommitContinuedTake(appended, appended.GetEnvelope(100), SampleCaptureSource.DeckB);
        UpdateButtons();
        Run(ApplicationCommands.Undo, this);
        RequireStemCheck(ReferenceEquals(sample, newTake), "Append undo failed.");
        Run(ApplicationCommands.Redo, this);
        RequireStemCheck(ReferenceEquals(sample, appended) && Selection(appended).StartFrame == newTake.FrameCount,
            "Append redo failed.");
        var untilCancel = journal.Position;
        await BeginRecording();
        RequireStemCheck(!journal.CanUndo, "Undo must be unavailable during capture.");
        CancelRecording(this, new RoutedEventArgs());
        RequireStemCheck(journal.CanUndo && untilCancel == journal.Position, "Canceled capture inserted an edit.");
        return new { oneEntryPerDrag = true, dockedRedo = true, popOutUndo = true, nativeTextUndo = true,
            redoBranchCleared = true, clipPcmRestored = true, stemRouting = true, newAppendCancel = true };
    }
}
