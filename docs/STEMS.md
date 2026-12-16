# Local stem splitting

Open **Sampler**, record or grab a take, and highlight the section you want. Click **Split into stems**. Vocals, Drums, Bass, and Other have their own labeled waveform lanes. They share the same selection and playhead, and **Play selection** auditions the active stems together. **Mute** fades the waveform and silences that lane in the mix. Its timing, controls and individual WAV remain available. **Solo** isolates one stem. Use a lane's save action or drag its highlighted waveform to export that stem. The speed setting applies to preview and WAV export. The split uses the selected recording frames at their original captured speed.

Each stem has an optional gate, off by default. Enable it and adjust the threshold to gently attenuate quiet passages. The same processing applies to preview and to individual WAVs. The gate preserves the original stem and leaves overlapping sound during louder passages.

The original take stays in the Sampler for the current WindowMix session. Use **Cancel split** to stop a running job. Separation is an estimate, so parts may overlap or contain artifacts. A longer range takes more time on CPU.

## Recording and audition

- **Record New** starts a separate raw take. **Stop recording** keeps it. **Cancel** discards only the current attempt.
- Choose a raw lane and press **Continue Recording** to append at the end, even if the current selection starts earlier. The appended span becomes the new selection. The limit is five minutes per raw take.
- **Split into stems** operates on the highlighted raw range. Select the numbered stem group to reopen it. The original split stays attached when you append, so the newly selected tail can have its own split.
- **Take history** holds up to four previous takes within 160 MiB. Use the take picker to recover an earlier take or Ctrl+Z to undo the last edit across the mixer. Completed splits stay available beyond recent history, up to 64 groups and 384 MiB of pinned sample data. Save WAVs before quitting.
- Click a waveform to set a cue without altering In or Out. **Play from here** starts at the cue and ends at Out if inside the selection, otherwise at the end of the active audio. **Play selection** or **Space** uses In and Out. Press again to stop. **Loop** repeats the selection for audition. Exports always contain one pass.
- Drag inside the highlight to slide the selection. Drag the edges to trim. Drag from outside the highlight or hold Shift to make a new selection. Move an inside drag beyond the waveform to export its last in-bounds range as a WAV. Canceling the drop keeps the selection.
- **Solo** isolates one lane and unmutes it. All waveforms stay in place, including when every lane is muted. A per-lane gate indicator shows Off, Ready, Open or the current reduction. Try −24 dB on a soloed stem with a quiet gap. The gate can reduce that gap by up to 12 dB. Loud or sustained leakage can keep the gate open, including across short gaps.

## Moving audio in a stem

1. Open a split group. Enable **Edit clips** above its waveforms. The narrow strips represent audio clips. The waveforms below still select, slide and export ranges.
2. Click a clip to select it and place the common playhead. Press **Split at playhead**. Drag either piece horizontally on that strip. Only that stem changes.
3. Clips stay inside the split range. Gaps are silent. The most recently moved clip plays on top where pieces overlap. Moving a piece preserves its source and length. Use the lower edge of a strip to reach an overlapping piece.
4. Use **Undo** and **Redo** for edits in chronological order across the entire mixer. Open **History** in the main window or pop-out to see the action list.
5. Set In and Out on the waveform. Loop the edited mix, or mute and solo to compare. Save stem mix exports one pass with the current routing. A lane's own Save or drag exports just that lane, including its clip timing, speed and gate.

## Session history

**Ctrl+Z** undoes an action. **Ctrl+Y** redoes one. The mixer and floating Sampler share one action list. In a text editor or browser the usual native shortcuts still apply. The session keeps up to 96 actions and trims older entries as retained audio grows. New edits clear the redo branch. History pauses during recording and separation.

Covered actions include waveform selection and trims, take changes, recorded and appended audio, grabs, splitting and switching groups, clip cuts and moves, gate settings, mute and solo, Sampler speed and loop, manual deck tempo, pitch preservation, EQ, deck level, mute, master level and the crossfader including completed automatic fades. One continuous drag counts as one action.

Play, pause, cue placement, recording source choice, browser navigation and accounts, automatic tempo detection and follow updates, window arrangement, visual settings, controller learning, and external file actions stay outside the journal. Undo never deletes your exported WAV or reverses a drop into another app. Save your audio before quitting.

## Optional Windows setup

WindowMix uses a separately installed local Open-Unmix backend. Use the [setup script](../scripts/Set-Up-Stems.ps1) from the main branch. Save the raw file as Set-Up-Stems.ps1 and review it before running. Install [64-bit Python](https://www.python.org/downloads/windows/) 3.10, 3.11, or 3.12 with the Windows Python launcher. In PowerShell, open the folder containing the script and run:

```powershell
.\Set-Up-Stems.ps1
```

The setup downloads the pinned CPU engine and verifies the official UMX-HQ model files. Allow about 1 GB of free disk space. Setup installs under `%LOCALAPPDATA%\WindowMix\StemTools` by default. If setup is interrupted, run it again. It reuses model files that pass verification.

Setup uses the internet for software and weights. Splitting itself uses local files only. WindowMix writes the chosen range to a temporary job directory for inference and removes that directory when the job ends. WAVs saved or dragged out of the Sampler remain available. Neither the engine, weights, nor example audio is included in the desktop source archive.

Open-Unmix is MIT-licensed. The model authors list the UMX-HQ v1.0.1 weights under MIT in their official deposit. Use audio you have permission to split and export. [Open-Unmix source and license](https://github.com/sigsep/open-unmix-pytorch/tree/v1.3.0) · [UMX-HQ model deposit and license](https://zenodo.org/records/3370489)
